using IglesiaBackend.Features.OrganizationStructures;
using IglesiaBackend.Shared.Extensions;
using IglesiaBackend.Shared.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IglesiaBackend.Features.Members;

/// <summary>
/// Servicio de negocio para la gestión del directorio de miembros, preferencias visuales personales y bajas seguras.
/// Aplica Row-Level Security descendente, cédula única opcional, fotos privadas en Cloudflare R2 y sincronización atómica con Users.
/// </summary>
public class MemberService
{
    private readonly MemberRepository _repository;
    private readonly OrganizationStructureRepository _orgRepository;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly CloudflareR2StorageService _storage;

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
    /// Procesa la carga masiva respetando alcance del rol: Admin/SuperAdmin hacen upsert; Lider solo crea miembros nuevos.
    /// Asigna automáticamente la sede destino (o sede raíz del líder) cuando una fila no trae estructura específica.
    /// </summary>
    public async Task<int> BulkUpsertAsync(MemberBulkDto bulkDto)
    {
        var isAdminOrSuper = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;
        var (allowedIds, currentMemberId) = await GetScopeForCurrentUserAsync();

        int? fallbackStructureId = bulkDto.TargetStructureId;
        if (!fallbackStructureId.HasValue && currentMemberId.HasValue)
        {
            fallbackStructureId = await _repository.ResolveDefaultChurchStructureIdAsync(currentMemberId.Value);
        }

        if (!isAdminOrSuper && fallbackStructureId.HasValue && allowedIds != null && !allowedIds.Contains(fallbackStructureId.Value))
            throw new UnauthorizedAccessException("La sede o estructura destino seleccionada está fuera de su rama organizacional.");

        var defaultRoleId = await _repository.ResolveDefaultBaseRoleIdAsync();
        int processedCount = 0;

        foreach (var dto in bulkDto.Members)
        {
            if (string.IsNullOrWhiteSpace(dto.FirstName)) continue;

            var rolesToAssign = (dto.Roles ?? new List<MemberRoleAssignmentDto>()).ToList();
            if (!isAdminOrSuper && allowedIds != null && rolesToAssign.Any(r => !allowedIds.Contains(r.StructureId)))
                throw new UnauthorizedAccessException("El archivo contiene asignaciones de estructura fuera de su rama organizacional.");

            if (rolesToAssign.Count == 0 && fallbackStructureId.HasValue && defaultRoleId.HasValue)
            {
                rolesToAssign.Add(new MemberRoleAssignmentDto
                {
                    StructureId = fallbackStructureId.Value,
                    RoleId = defaultRoleId.Value
                });
            }

            var normalizedDocument = dto.Document?.Trim();
            if (string.IsNullOrWhiteSpace(normalizedDocument))
            {
                var newEntity = MemberMapper.ToEntity(dto);
                await _repository.CreateAsync(newEntity, rolesToAssign);
                processedCount++;
                continue;
            }

            var existingEntity = await _repository.GetByDocumentAsync(normalizedDocument);
            if (existingEntity != null)
            {
                if (!isAdminOrSuper) continue;

                bool wasDeleted = existingEntity.IsDeleted;
                MemberMapper.UpdateEntity(existingEntity, dto);
                existingEntity.IsDeleted = wasDeleted;

                await _repository.UpdateAsync(existingEntity, rolesToAssign);
            }
            else
            {
                var newEntity = MemberMapper.ToEntity(dto);
                await _repository.CreateAsync(newEntity, rolesToAssign);
            }

            processedCount++;
        }

        return processedCount;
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