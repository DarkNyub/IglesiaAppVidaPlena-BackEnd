using IglesiaBackend.Features.OrganizationStructures;
using IglesiaBackend.Features.Users;
using IglesiaBackend.Shared.Dtos;
using IglesiaBackend.Shared.Extensions;
using IglesiaBackend.Shared.Services;
using Microsoft.AspNetCore.Identity;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IglesiaBackend.Features.Members;

/// <summary>
/// Servicio de negocio para directorio paginado de miembros, preferencias visuales, bajas seguras y Carga Masiva Unificada.
/// Aplica Row-Level Security descendente, cédula única opcional, fotos privadas R2 y transacciones atómicas por fila.
/// </summary>
public class MemberService
{
    private const string TempPasswordAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";

    private readonly MemberRepository _repository;
    private readonly OrganizationStructureRepository _orgRepository;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly CloudflareR2StorageService _storage;
    private readonly PasswordHasher<User> _passwordHasher = new();

    /// <summary>
    /// Inicializa el servicio inyectando repositorios concretos, contexto HTTP y almacenamiento privado Cloudflare R2.
    /// </summary>
    public MemberService(
        MemberRepository repository,
        OrganizationStructureRepository orgRepository,
        IHttpContextAccessor httpContextAccessor,
        CloudflareR2StorageService storage)
    {
        _repository = repository;
        _orgRepository = orgRepository;
        _httpContextAccessor = httpContextAccessor;
        _storage = storage;
    }

    /// <summary>
    /// Lista miembros respetando visibilidad descendente (BFS) y resolviendo nombres reales de auditoría en lote.
    /// </summary>
    public async Task<List<MemberDto>> GetAllAsync()
    {
        var (allowedIds, currentMemberId) = await GetScopeForCurrentUserAsync();
        var entities = await _repository.GetAllAsync(allowedIds, currentMemberId);

        var auditUserIds = entities
            .SelectMany(m => new[] { m.IdUserCreateAt, m.IdUserUpdateAt });
        var auditUsers = await _repository.GetAuditUsernamesAsync(auditUserIds);

        return entities.Select(m => MemberMapper.ToDto(m, auditUsers)).ToList();
    }

    /// <summary>
    /// Consulta miembros paginados en servidor aplicando RLS descendente y filtros por texto, estado, sede y cuenta.
    /// </summary>
    public async Task<PagedResult<MemberDto>> GetPagedAsync(
        string? search = null,
        string? status = null,
        int? structureId = null,
        bool? hasUserAccount = null,
        string sortBy = "name",
        bool ascending = true,
        int page = 1,
        int? pageSize = null)
    {
        var normalizedPage = page < 1 ? 1 : page;
        var defaultPageSize = await _repository.GetIntSettingAsync("DEFAULT_PAGE_SIZE", 25);
        var resolvedPageSize = Math.Clamp(pageSize ?? defaultPageSize, 5, 100);

        var (allowedIds, currentMemberId) = await GetScopeForCurrentUserAsync();

        List<int>? filterStructureIds = null;
        if (structureId.HasValue && structureId.Value > 0)
        {
            var tree = await _orgRepository.GetTreeByIdAsync(structureId.Value);
            var requestedSubtree = tree != null
                ? FlattenTreeIds(tree)
                : new List<int> { structureId.Value };

            if (allowedIds != null)
            {
                var allowedSet = allowedIds.ToHashSet();
                filterStructureIds = requestedSubtree.Where(id => allowedSet.Contains(id)).ToList();
                if (filterStructureIds.Count == 0)
                {
                    return new PagedResult<MemberDto>
                    {
                        Items = new List<MemberDto>(),
                        TotalCount = 0,
                        Page = normalizedPage,
                        PageSize = resolvedPageSize
                    };
                }
            }
            else
            {
                filterStructureIds = requestedSubtree;
            }
        }

        var (entities, totalCount) = await _repository.GetPagedAsync(
            allowedIds,
            currentMemberId,
            search,
            status,
            filterStructureIds,
            hasUserAccount,
            sortBy,
            ascending,
            normalizedPage,
            resolvedPageSize);

        var auditIds = entities.SelectMany(m => new[] { m.IdUserCreateAt, m.IdUserUpdateAt });
        var auditUsers = await _repository.GetAuditUsernamesAsync(auditIds);

        return new PagedResult<MemberDto>
        {
            Items = entities.Select(m => MemberMapper.ToDto(m, auditUsers)).ToList(),
            TotalCount = totalCount,
            Page = normalizedPage,
            PageSize = resolvedPageSize
        };
    }

    /// <summary>
    /// Busca miembros activos sin cuenta de acceso exigiendo al menos SEARCH_MIN_CHARS caracteres configurados en BD.
    /// </summary>
    public async Task<List<MemberSearchItemDto>> SearchAvailableForUserAsync(
        string query,
        int? includeCurrentMemberId = null)
    {
        var minChars = await _repository.GetIntSettingAsync("SEARCH_MIN_CHARS", 3);
        var trimmed = query?.Trim() ?? string.Empty;

        if (trimmed.Length < minChars)
            throw new ArgumentException($"Ingresa al menos {minChars} caracteres para buscar miembros.");

        var matches = await _repository.SearchAvailableForUserAsync(trimmed, includeCurrentMemberId);
        return matches.Select(m => new MemberSearchItemDto
        {
            Id = m.Id,
            FirstName = m.FirstName,
            LastName = m.LastName,
            Document = m.Document,
            Email = m.Email,
            PhotoUrl = m.PhotoUrl
        }).ToList();
    }

    /// <summary>
    /// Retorna las categorías distintas existentes en ExtraData para alimentar el autocompletado en Flutter.
    /// </summary>
    public Task<List<string>> GetExtraDataCategoriesAsync() =>
        _repository.GetDistinctExtraDataCategoriesAsync();

    /// <summary>
    /// Obtiene el detalle de un miembro verificando que pertenezca a la rama descendente del usuario autenticado (anti-BOLA).
    /// </summary>
    public async Task<MemberDto?> GetByIdAsync(int id)
    {
        var member = await _repository.GetByIdAsync(id);
        if (member == null) return null;

        var (allowedIds, currentMemberId) = await GetScopeForCurrentUserAsync();
        if (allowedIds != null)
        {
            if (member.IsDeleted) return null;

            var isSelf = currentMemberId.HasValue && member.Id == currentMemberId.Value;
            var inAllowedBranch = member.OrganizationMemberships.Any(om =>
                !om.IsDeleted && om.IsActive && allowedIds.Contains(om.OrganizationStructureId));

            if (!isSelf && !inAllowedBranch)
                throw new UnauthorizedAccessException("No tiene permisos para consultar un miembro fuera de su rama organizacional.");
        }

        var auditUsers = await _repository.GetAuditUsernamesAsync(new[] { member.IdUserCreateAt, member.IdUserUpdateAt });
        return MemberMapper.ToDto(member, auditUsers);
    }

    /// <summary>
    /// Crea un nuevo miembro validando cédula única, alcance del líder en estructuras y evitando miembros sueltos.
    /// </summary>
    public async Task<MemberDto> CreateAsync(MemberCreateUpdateDto dto)
    {
        var normalizedDocument = dto.Document?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedDocument)
            && await _repository.ExistsActiveDocumentAsync(normalizedDocument))
        {
            throw new InvalidOperationException($"Ya existe un miembro activo registrado con el documento '{normalizedDocument}'.");
        }

        var rolesToAssign = (dto.Roles ?? new List<MemberRoleAssignmentDto>()).ToList();
        var (allowedIds, currentMemberId) = await GetScopeForCurrentUserAsync();

        if (allowedIds != null)
        {
            if (rolesToAssign.Any(r => !allowedIds.Contains(r.StructureId)))
                throw new UnauthorizedAccessException("No puede asignar un miembro a estructuras fuera de su rama descendente.");
        }

        if (rolesToAssign.Count == 0 && currentMemberId.HasValue)
        {
            var defaultStructureId = await _repository.ResolveDefaultChurchStructureIdAsync(currentMemberId.Value);
            var defaultRoleId = await _repository.ResolveDefaultBaseRoleIdAsync();

            if (defaultStructureId.HasValue && defaultRoleId.HasValue)
            {
                rolesToAssign.Add(new MemberRoleAssignmentDto
                {
                    StructureId = defaultStructureId.Value,
                    RoleId = defaultRoleId.Value
                });
            }
        }

        var entity = MemberMapper.ToEntity(dto);

        if (!string.IsNullOrEmpty(dto.PhotoBase64))
        {
            entity.PhotoUrl = await _storage.UploadImageAsync(dto.PhotoBase64, "members", "photo.jpg");
        }

        var created = await _repository.CreateAsync(entity, rolesToAssign);
        var auditUsers = await _repository.GetAuditUsernamesAsync(new[] { created.IdUserCreateAt, created.IdUserUpdateAt });

        return MemberMapper.ToDto(created, auditUsers);
    }

    /// <summary>
    /// Actualiza los datos y cargos de un miembro verificando unicidad de cédula si fue diligenciada.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, MemberCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        var normalizedDocument = dto.Document?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedDocument)
            && await _repository.ExistsActiveDocumentAsync(normalizedDocument, excludeMemberId: id))
        {
            throw new InvalidOperationException($"Ya existe otro miembro activo con el documento '{normalizedDocument}'.");
        }

        MemberMapper.UpdateEntity(entity, dto);

        if (!string.IsNullOrEmpty(dto.PhotoBase64))
        {
            entity.PhotoUrl = await _storage.UploadImageAsync(dto.PhotoBase64, "members", "photo.jpg");
        }

        await _repository.UpdateAsync(entity, dto.Roles ?? new List<MemberRoleAssignmentDto>());
        return true;
    }

    /// <summary>
    /// Actualiza exclusivamente el bloque ui_config personal del usuario autenticado dentro de su Member.ExtraData.
    /// Permite guardar tema, colores y densidad a cualquier rol sin conceder edición general de miembros.
    /// </summary>
    public async Task<bool> UpdateMyUiConfigAsync(JsonElement uiConfig)
    {
        var currentMemberId = _httpContextAccessor.HttpContext?.GetMemberId()
            ?? throw new UnauthorizedAccessException("El usuario autenticado no tiene un perfil de miembro asociado.");

        var entity = await _repository.GetByIdAsync(currentMemberId);
        if (entity == null || entity.IsDeleted) return false;

        var rootObject = ParseExtraDataObject(entity.ExtraData);
        rootObject["ui_config"] = JsonNode.Parse(uiConfig.GetRawText());

        entity.ExtraData = JsonDocument.Parse(rootObject.ToJsonString());
        await _repository.UpdateSimpleAsync(entity);
        return true;
    }

    /// <summary>
    /// Da de baja lógica al miembro desactivando automáticamente su usuario vinculado en la misma transacción.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null || entity.IsDeleted) return false;

        AppendStatusLog(entity, "Accion: Dado de baja");
        await _repository.DeactivateWithUserAsync(entity);
        return true;
    }

    /// <summary>
    /// Alterna el estado lógico del miembro: la baja desactiva al User atómicamente; la reactivación NO reactiva al User.
    /// Registra la trazabilidad en extra_data["attributes"] con marca de tiempo UTC.
    /// </summary>
    public async Task<bool> ToggleStatusAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        bool isReactivating = entity.IsDeleted;

        if (isReactivating)
        {
            if (!string.IsNullOrWhiteSpace(entity.Document)
                && await _repository.ExistsActiveDocumentAsync(entity.Document, excludeMemberId: id))
            {
                throw new InvalidOperationException($"No se puede reactivar: ya existe otro miembro activo con el documento '{entity.Document}'.");
            }

            AppendStatusLog(entity, "Accion: Reactivado por SuperAdmin");
            entity.IsDeleted = false;
            entity.DeletedAt = null;
            entity.IdUserDeletedAt = null;

            await _repository.UpdateSimpleAsync(entity);
        }
        else
        {
            AppendStatusLog(entity, "Accion: Dado de baja por SuperAdmin");
            await _repository.DeactivateWithUserAsync(entity);
        }

        return true;
    }

    /// <summary>
    /// Ejecuta Carga Masiva Unificada con transacción atómica por fila, actualización diferencial y alta opcional de User.
    /// Retorna conteos detallados, contraseñas temporales (MustChangePassword = true) y el texto listo para descargar en .txt.
    /// </summary>
    public async Task<MemberBulkUploadResultDto> BulkUpsertAsync(MemberBulkDto bulkDto)
    {
        var isAdminOrSuper = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;
        var (allowedIds, currentMemberId) = await GetScopeForCurrentUserAsync();
        var (validStructures, validChurchRoles, activeSystemRoles) = await _repository.GetActiveCatalogLookupsAsync();

        int? fallbackStructureId = bulkDto.TargetStructureId;
        if (!fallbackStructureId.HasValue && currentMemberId.HasValue)
        {
            fallbackStructureId = await _repository.ResolveDefaultChurchStructureIdAsync(currentMemberId.Value);
        }

        if (fallbackStructureId.HasValue && !validStructures.Contains(fallbackStructureId.Value))
            throw new InvalidOperationException("La sede o estructura destino seleccionada no existe o está inactiva.");

        if (!isAdminOrSuper && fallbackStructureId.HasValue && allowedIds != null && !allowedIds.Contains(fallbackStructureId.Value))
            throw new UnauthorizedAccessException("La sede o estructura destino seleccionada está fuera de su rama organizacional.");

        var defaultRoleId = await _repository.ResolveDefaultBaseRoleIdAsync();
        var defaultLiderSystemRoleId = activeSystemRoles
            .FirstOrDefault(r => r.Value.Equals("Lider", StringComparison.OrdinalIgnoreCase)).Key;

        var result = new MemberBulkUploadResultDto();

        for (int index = 0; index < bulkDto.Members.Count; index++)
        {
            var dto = bulkDto.Members[index];
            var rowNum = dto.RowNumber > 0 ? dto.RowNumber : index + 2;
            var fullName = $"{dto.FirstName?.Trim()} {dto.LastName?.Trim()}".Trim();
            var normalizedDocument = string.IsNullOrWhiteSpace(dto.Document) ? null : dto.Document.Trim();

            var rowResult = new MemberBulkRowResultDto
            {
                RowNumber = rowNum,
                FullName = string.IsNullOrWhiteSpace(fullName) ? "(Sin nombre)" : fullName,
                Document = normalizedDocument
            };

            try
            {
                if (string.IsNullOrWhiteSpace(dto.FirstName) || string.IsNullOrWhiteSpace(dto.LastName))
                    throw new InvalidOperationException("Nombres y Apellidos son obligatorios.");

                var rolesToAssign = (dto.Roles ?? new List<MemberRoleAssignmentDto>())
                    .Where(r => r.StructureId > 0 && r.RoleId > 0)
                    .ToList();

                foreach (var role in rolesToAssign)
                {
                    if (!validStructures.Contains(role.StructureId))
                        throw new InvalidOperationException($"El ID de estructura {role.StructureId} no existe o está inactivo.");

                    if (!validChurchRoles.Contains(role.RoleId))
                        throw new InvalidOperationException($"El ID de cargo eclesiástico {role.RoleId} no existe o está inactivo.");

                    if (!isAdminOrSuper && allowedIds != null && !allowedIds.Contains(role.StructureId))
                        throw new UnauthorizedAccessException($"La estructura {role.StructureId} está fuera de su rama organizacional.");
                }

                if (rolesToAssign.Count == 0)
                {
                    if (!fallbackStructureId.HasValue || !defaultRoleId.HasValue)
                        throw new InvalidOperationException("Debe seleccionar una Sede destino para evitar miembros sueltos.");

                    rolesToAssign.Add(new MemberRoleAssignmentDto
                    {
                        StructureId = fallbackStructureId.Value,
                        RoleId = defaultRoleId.Value
                    });
                }

                var existingEntity = normalizedDocument != null
                    ? await _repository.GetByDocumentAsync(normalizedDocument)
                    : null;

                if (existingEntity != null)
                {
                    if (!isAdminOrSuper)
                    {
                        rowResult.Status = "SKIPPED";
                        rowResult.Detail = "Cédula ya registrada; el rol Lider solo puede agregar miembros nuevos.";
                        result.SkippedCount++;
                        result.Items.Add(rowResult);
                        continue;
                    }

                    var changedFields = ApplyDifferentialUpdates(existingEntity, dto);
                    User? newUser = null;
                    int? newSystemRoleId = null;
                    string? tempPassword = null;

                    if (dto.CreateUser && !existingEntity.IsDeleted && (existingEntity.User == null || existingEntity.User.IsDeleted))
                    {
                        (newUser, newSystemRoleId, tempPassword) = await BuildBulkUserAsync(
                            dto,
                            isAdminOrSuper,
                            activeSystemRoles,
                            defaultLiderSystemRoleId);
                    }

                    var rolesAdded = await _repository.UpdateMemberAtomicAsync(
                        existingEntity,
                        rolesToAssign,
                        newUser,
                        newSystemRoleId);

                    if (rolesAdded) changedFields.Add("Cargos/Estructura");

                    if (newUser != null)
                    {
                        result.UsersCreatedCount++;
                        rowResult.GeneratedUsername = newUser.Username;
                        rowResult.TemporaryPassword = tempPassword;
                        changedFields.Add("Cuenta de Usuario");
                    }

                    if (changedFields.Count > 0)
                    {
                        rowResult.Status = "UPDATED";
                        rowResult.ChangedFields = changedFields;
                        rowResult.Detail = $"Actualizado: {string.Join(", ", changedFields)}.";
                        result.UpdatedCount++;
                    }
                    else
                    {
                        rowResult.Status = "UNCHANGED";
                        rowResult.Detail = "Sin cambios respecto a los datos registrados.";
                        result.UnchangedCount++;
                    }
                }
                else
                {
                    var newMember = MemberMapper.ToEntity(dto);
                    User? newUser = null;
                    int? newSystemRoleId = null;
                    string? tempPassword = null;

                    if (dto.CreateUser)
                    {
                        (newUser, newSystemRoleId, tempPassword) = await BuildBulkUserAsync(
                            dto,
                            isAdminOrSuper,
                            activeSystemRoles,
                            defaultLiderSystemRoleId);
                    }

                    await _repository.CreateMemberAtomicAsync(
                        newMember,
                        rolesToAssign,
                        newUser,
                        newSystemRoleId);

                    result.CreatedCount++;
                    rowResult.Status = "CREATED";
                    rowResult.Detail = newUser != null
                        ? "Miembro y cuenta temporal creados."
                        : "Miembro creado exitosamente.";

                    if (newUser != null)
                    {
                        result.UsersCreatedCount++;
                        rowResult.GeneratedUsername = newUser.Username;
                        rowResult.TemporaryPassword = tempPassword;
                    }
                }
            }
            catch (Exception ex)
            {
                rowResult.Status = "ERROR";
                rowResult.Detail = ex.Message;
                result.ErrorCount++;
            }

            result.Items.Add(rowResult);
        }

        result.Count = result.CreatedCount + result.UpdatedCount;
        result.Message = $"Proceso finalizado: {result.CreatedCount} creados, {result.UpdatedCount} actualizados, {result.UsersCreatedCount} usuarios nuevos, {result.ErrorCount} errores.";
        result.ReportText = BuildBulkReportText(result);

        return result;
    }

    /// <summary>
    /// Construye la cuenta User temporal validando permisos de rol (prohibido SuperAdmin; Lider solo asigna Lider).
    /// </summary>
    private async Task<(User User, int SystemRoleId, string TempPassword)> BuildBulkUserAsync(
        MemberBulkItemDto dto,
        bool actorIsAdminOrSuper,
        Dictionary<int, string> activeSystemRoles,
        int defaultLiderSystemRoleId)
    {
        var targetRoleId = dto.SystemRoleId.HasValue && dto.SystemRoleId.Value > 0
            ? dto.SystemRoleId.Value
            : defaultLiderSystemRoleId;

        if (targetRoleId <= 0 || !activeSystemRoles.TryGetValue(targetRoleId, out var targetRoleName))
            throw new InvalidOperationException("El rol técnico de sistema indicado para el usuario no existe o está inactivo.");

        if (targetRoleName.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("No está permitido crear cuentas con rol SuperAdmin mediante carga masiva.");

        if (!actorIsAdminOrSuper && !targetRoleName.Equals("Lider", StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Un líder solo puede delegar cuentas nuevas con rol técnico Lider.");

        var resolvedUsername = await ResolveUniqueUsernameAsync(dto);
        var tempPassword = GenerateTemporaryPassword(10);

        var user = new User
        {
            Username = resolvedUsername,
            IsActive = true,
            MustChangePassword = true,
            IsDeleted = false
        };
        user.PasswordHash = _passwordHasher.HashPassword(user, tempPassword);

        return (user, targetRoleId, tempPassword);
    }

    /// <summary>
    /// Resuelve un username explícito (rechazando duplicados) o genera uno único limpio a partir del correo/nombre.
    /// </summary>
    private async Task<string> ResolveUniqueUsernameAsync(MemberBulkItemDto dto)
    {
        if (!string.IsNullOrWhiteSpace(dto.Username))
        {
            var explicitUsername = dto.Username.Trim().ToLowerInvariant();
            if (await _repository.ExistsActiveUsernameAsync(explicitUsername))
                throw new InvalidOperationException($"El nombre de usuario '{explicitUsername}' ya está registrado.");
            return explicitUsername;
        }

        string baseCandidate;
        if (!string.IsNullOrWhiteSpace(dto.Email) && dto.Email.Contains('@'))
        {
            baseCandidate = dto.Email.Trim().ToLowerInvariant();
        }
        else
        {
            var first = SanitizeSlug(dto.FirstName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "user");
            var last = SanitizeSlug(dto.LastName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "vp");
            baseCandidate = $"{first}.{last}";
        }

        var candidate = baseCandidate;
        int suffix = 1;
        while (await _repository.ExistsActiveUsernameAsync(candidate))
        {
            candidate = $"{baseCandidate}{suffix}";
            suffix++;
        }

        return candidate;
    }

    /// <summary>
    /// Actualiza sobre el miembro existente únicamente los campos que vienen diligenciados y son diferentes al valor actual.
    /// </summary>
    private static List<string> ApplyDifferentialUpdates(Member existing, MemberBulkItemDto dto)
    {
        var changed = new List<string>();

        var newFirst = dto.FirstName.Trim();
        if (!string.IsNullOrWhiteSpace(newFirst) && !string.Equals(existing.FirstName, newFirst, StringComparison.Ordinal))
        {
            existing.FirstName = newFirst;
            changed.Add("Nombres");
        }

        var newLast = dto.LastName.Trim();
        if (!string.IsNullOrWhiteSpace(newLast) && !string.Equals(existing.LastName, newLast, StringComparison.Ordinal))
        {
            existing.LastName = newLast;
            changed.Add("Apellidos");
        }

        var newPhone = dto.Phone?.Trim();
        if (!string.IsNullOrWhiteSpace(newPhone) && !string.Equals(existing.Phone, newPhone, StringComparison.Ordinal))
        {
            existing.Phone = newPhone;
            changed.Add("Teléfono");
        }

        var newEmail = dto.Email?.Trim();
        if (!string.IsNullOrWhiteSpace(newEmail) && !string.Equals(existing.Email, newEmail, StringComparison.OrdinalIgnoreCase))
        {
            existing.Email = newEmail;
            changed.Add("Email");
        }

        var newAddress = dto.Address?.Trim();
        if (!string.IsNullOrWhiteSpace(newAddress) && !string.Equals(existing.Address, newAddress, StringComparison.Ordinal))
        {
            existing.Address = newAddress;
            changed.Add("Dirección");
        }

        if (dto.BirthDate.HasValue && existing.BirthDate?.Date != dto.BirthDate.Value.Date)
        {
            existing.BirthDate = dto.BirthDate;
            changed.Add("Fecha de Nacimiento");
        }

        return changed;
    }

    /// <summary>
    /// Formatea el reporte plano descargable (.txt) con resumen, credenciales temporales generadas y errores por fila.
    /// </summary>
    private static string BuildBulkReportText(MemberBulkUploadResultDto summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== REPORTE DE CARGA MASIVA UNIFICADA — VIDA PLENA ===");
        sb.AppendLine($"Fecha UTC: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Creados: {summary.CreatedCount} | Actualizados: {summary.UpdatedCount} | Sin cambios: {summary.UnchangedCount} | Omitidos: {summary.SkippedCount} | Errores: {summary.ErrorCount}");
        sb.AppendLine($"Cuentas de acceso creadas (con cambio obligatorio de clave): {summary.UsersCreatedCount}");
        sb.AppendLine("------------------------------------------------------");

        foreach (var item in summary.Items)
        {
            var docTag = string.IsNullOrWhiteSpace(item.Document) ? "Sin doc" : item.Document;
            sb.Append($"Fila {item.RowNumber} | [{item.Status}] {item.FullName} ({docTag}) -> {item.Detail}");
            if (!string.IsNullOrWhiteSpace(item.GeneratedUsername))
            {
                sb.Append($" | Usuario: {item.GeneratedUsername} | Clave temporal: {item.TemporaryPassword}");
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    /// <summary>
    /// Genera una contraseña temporal criptográficamente aleatoria de la longitud indicada sin caracteres ambiguos.
    /// </summary>
    private static string GenerateTemporaryPassword(int length)
    {
        var chars = new char[length];
        for (int i = 0; i < length; i++)
        {
            chars[i] = TempPasswordAlphabet[RandomNumberGenerator.GetInt32(TempPasswordAlphabet.Length)];
        }
        return new string(chars);
    }

    /// <summary>
    /// Remueve tildes y caracteres no alfanuméricos de un fragmento de texto para construir usernames limpios.
    /// </summary>
    private static string SanitizeSlug(string input)
    {
        var normalized = input.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(ch))
                sb.Append(ch);
        }
        return sb.Length > 0 ? sb.ToString() : "usuario";
    }

    /// <summary>
    /// Aplana un sub-árbol organizacional en memoria a la lista de IDs descendientes para filtrar listados.
    /// </summary>
    private static List<int> FlattenTreeIds(OrganizationStructure root)
    {
        var ids = new List<int>();
        var stack = new Stack<OrganizationStructure>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            ids.Add(node.Id);
            foreach (var child in node.Children)
                stack.Push(child);
        }

        return ids;
    }

    /// <summary>
    /// Determina el alcance jerárquico del usuario autenticado usando un único recorrido BFS compartido.
    /// Retorna allowedIds = null para SuperAdmin/Admin (acceso global) o la lista de IDs permitidos para Lider.
    /// </summary>
    private async Task<(List<int>? AllowedStructureIds, int? CurrentMemberId)> GetScopeForCurrentUserAsync()
    {
        var context = _httpContextAccessor.HttpContext;
        if (context == null) return (new List<int>(), null);

        var currentMemberId = context.GetMemberId();
        if (context.IsAdminOrSuperAdmin())
            return (null, currentMemberId);

        if (!currentMemberId.HasValue)
            return (new List<int>(), null);

        var allowedIds = await _orgRepository.GetDescendingStructureIdsAsync(currentMemberId.Value);
        return (allowedIds, currentMemberId);
    }

    /// <summary>
    /// Agrega un registro de auditoría en extra_data["attributes"] usando UTC y conservando ui_config y atributos previos.
    /// </summary>
    private static void AppendStatusLog(Member entity, string actionText)
    {
        var rootObject = ParseExtraDataObject(entity.ExtraData);

        if (rootObject["attributes"] is not JsonArray attributesArray)
        {
            attributesArray = new JsonArray();
            rootObject["attributes"] = attributesArray;
        }

        attributesArray.Add(new JsonObject
        {
            ["category"] = "System Log",
            ["key"] = "Status Change",
            ["value"] = $"{actionText} | Fecha UTC: {DateTime.UtcNow:yyyy-MM-dd HH:mm}"
        });

        entity.ExtraData = JsonDocument.Parse(rootObject.ToJsonString());
    }

    /// <summary>
    /// Parsea ExtraData como JsonObject seguro y migra el arreglo heredado "items" hacia la clave canónica "attributes".
    /// </summary>
    private static JsonObject ParseExtraDataObject(JsonDocument? extraData)
    {
        JsonObject? jsonObject = null;

        if (extraData != null)
        {
            try
            {
                jsonObject = JsonNode.Parse(extraData.RootElement.GetRawText()) as JsonObject;
            }
            catch
            {
                jsonObject = null;
            }
        }

        jsonObject ??= new JsonObject();

        if (jsonObject["items"] is JsonArray legacyItems)
        {
            if (jsonObject["attributes"] is not JsonArray attributesArray)
            {
                attributesArray = new JsonArray();
                jsonObject["attributes"] = attributesArray;
            }

            foreach (var item in legacyItems)
            {
                if (item != null)
                    attributesArray.Add(item.DeepClone());
            }

            jsonObject.Remove("items");
        }

        return jsonObject;
    }
}