using IglesiaBackend.Data;
using IglesiaBackend.Features.OrganizationMembers;
using IglesiaBackend.Features.Users;
using IglesiaBackend.Features.UserSystemRoles;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace IglesiaBackend.Features.Members;

/// <summary>
/// Repositorio concreto para consultas jerárquicas paginadas, búsqueda en servidor y transacciones atómicas sobre miembros.
/// Aplica visibilidad descendente (RLS), resuelve nombres de auditoría en lote y soporta Carga Masiva Unificada por fila.
/// </summary>
public class MemberRepository
{
    private readonly AppDbContext _context;

    /// <summary>
    /// Inicializa el repositorio con el contexto de base de datos PostgreSQL.
    /// </summary>
    public MemberRepository(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Lista miembros aplicando aislamiento descendente cuando allowedStructureIds es distinto de null.
    /// Los administradores ven también registros dados de baja; los líderes ven únicamente miembros activos de su rama.
    /// </summary>
    public async Task<List<Member>> GetAllAsync(List<int>? allowedStructureIds, int? currentMemberId)
    {
        var query = BuildScopedBaseQuery(allowedStructureIds, currentMemberId);
        if (query == null)
            return new List<Member>();

        return await query
            .OrderBy(m => m.FirstName)
            .ThenBy(m => m.LastName)
            .ToListAsync();
    }

    /// <summary>
    /// Consulta miembros paginados en servidor aplicando aislamiento descendente, búsqueda y filtros combinados.
    /// </summary>
    public async Task<(List<Member> Items, int TotalCount)> GetPagedAsync(
        List<int>? allowedStructureIds,
        int? currentMemberId,
        string? search,
        string? status,
        List<int>? filterStructureIds,
        bool? hasUserAccount,
        string sortBy,
        bool ascending,
        int page,
        int pageSize)
    {
        var query = BuildScopedBaseQuery(allowedStructureIds, currentMemberId);
        if (query == null)
            return (new List<Member>(), 0);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(m =>
                m.FirstName.ToLower().Contains(term) ||
                m.LastName.ToLower().Contains(term) ||
                (m.Document != null && m.Document.ToLower().Contains(term)) ||
                (m.Email != null && m.Email.ToLower().Contains(term)) ||
                (m.Phone != null && m.Phone.ToLower().Contains(term)));
        }

        if (allowedStructureIds == null)
        {
            var normalizedStatus = status?.Trim().ToLowerInvariant();
            if (normalizedStatus == "active")
                query = query.Where(m => !m.IsDeleted);
            else if (normalizedStatus == "deleted")
                query = query.Where(m => m.IsDeleted);
        }

        if (filterStructureIds != null && filterStructureIds.Count > 0)
        {
            query = query.Where(m => m.OrganizationMemberships.Any(om =>
                !om.IsDeleted && om.IsActive && filterStructureIds.Contains(om.OrganizationStructureId)));
        }

        if (hasUserAccount.HasValue)
        {
            query = hasUserAccount.Value
                ? query.Where(m => m.User != null && !m.User.IsDeleted)
                : query.Where(m => m.User == null || m.User.IsDeleted);
        }

        var totalCount = await query.CountAsync();

        var orderedQuery = (sortBy?.Trim().ToLowerInvariant()) switch
        {
            "email" => ascending
                ? query.OrderBy(m => m.Email ?? string.Empty).ThenBy(m => m.FirstName)
                : query.OrderByDescending(m => m.Email ?? string.Empty).ThenByDescending(m => m.FirstName),
            "status" => ascending
                ? query.OrderBy(m => m.IsDeleted).ThenBy(m => m.FirstName)
                : query.OrderByDescending(m => m.IsDeleted).ThenBy(m => m.FirstName),
            _ => ascending
                ? query.OrderBy(m => m.FirstName).ThenBy(m => m.LastName)
                : query.OrderByDescending(m => m.FirstName).ThenByDescending(m => m.LastName)
        };

        var items = await orderedQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, totalCount);
    }

    /// <summary>
    /// Busca en servidor miembros activos sin cuenta de acceso para poblar el selector de Nuevo Usuario.
    /// Evita descargar el directorio completo y permite incluir al miembro actualmente vinculado en modo edición.
    /// </summary>
    public async Task<List<Member>> SearchAvailableForUserAsync(
        string search,
        int? includeCurrentMemberId,
        int maxResults = 25)
    {
        var term = search.Trim().ToLower();

        return await _context.Members
            .AsNoTracking()
            .Where(m => !m.IsDeleted
                && (m.User == null || m.User.IsDeleted || (includeCurrentMemberId.HasValue && m.Id == includeCurrentMemberId.Value))
                && (m.FirstName.ToLower().Contains(term)
                    || m.LastName.ToLower().Contains(term)
                    || (m.Document != null && m.Document.ToLower().Contains(term))
                    || (m.Email != null && m.Email.ToLower().Contains(term))))
            .OrderBy(m => m.FirstName)
            .ThenBy(m => m.LastName)
            .Take(maxResults)
            .ToListAsync();
    }

    /// <summary>
    /// Extrae todas las categorías distintas registradas en ExtraData (attributes) para autocompletado en Flutter.
    /// </summary>
    public async Task<List<string>> GetDistinctExtraDataCategoriesAsync()
    {
        var rawDocuments = await _context.Members
            .AsNoTracking()
            .Where(m => !m.IsDeleted && m.ExtraData != null)
            .Select(m => m.ExtraData)
            .ToListAsync();

        var categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var doc in rawDocuments)
        {
            if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Object)
                continue;

            ExtractCategoriesFromArray(doc.RootElement, "attributes", categories);
            ExtractCategoriesFromArray(doc.RootElement, "items", categories);
        }

        categories.Remove("System Log");
        return categories.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Lee un parámetro entero desde SystemSettings devolviendo fallback cuando la clave no existe o no es numérica.
    /// </summary>
    public async Task<int> GetIntSettingAsync(string key, int fallback)
    {
        var rawValue = await _context.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync();

        return int.TryParse(rawValue, out var parsed) ? parsed : fallback;
    }

    /// <summary>
    /// Carga diccionarios de catálogos activos (estructuras, cargos eclesiásticos y roles técnicos) para validar carga masiva sin N+1.
    /// </summary>
    public async Task<(HashSet<int> StructureIds, HashSet<int> ChurchRoleIds, Dictionary<int, string> SystemRoles)> GetActiveCatalogLookupsAsync()
    {
        var structureIds = await _context.OrganizationStructures
            .AsNoTracking()
            .Where(s => !s.IsDeleted)
            .Select(s => s.Id)
            .ToHashSetAsync();

        var churchRoleIds = await _context.ChurchFunctionRoles
            .AsNoTracking()
            .Where(r => !r.IsDeleted)
            .Select(r => r.Id)
            .ToHashSetAsync();

        var systemRoles = await _context.SystemRoles
            .AsNoTracking()
            .Where(r => !r.IsDeleted)
            .ToDictionaryAsync(r => r.Id, r => r.Name);

        return (structureIds, churchRoleIds, systemRoles);
    }

    /// <summary>
    /// Verifica si un nombre de usuario ya está ocupado entre cuentas no eliminadas (insensible a mayúsculas).
    /// </summary>
    public async Task<bool> ExistsActiveUsernameAsync(string username)
    {
        var normalized = username.Trim().ToLower();
        return await _context.Users
            .AsNoTracking()
            .AnyAsync(u => !u.IsDeleted && u.Username.ToLower() == normalized);
    }

    /// <summary>
    /// Crea miembro, asignaciones organizacionales y cuenta User opcional dentro de una transacción atómica por fila.
    /// Si falla cualquier inserción (ej. conflicto de username o FK), revierte toda la fila y limpia el ChangeTracker.
    /// </summary>
    public async Task CreateMemberAtomicAsync(
        Member member,
        List<MemberRoleAssignmentDto> roles,
        User? optionalUser,
        int? optionalSystemRoleId)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            _context.Members.Add(member);
            await _context.SaveChangesAsync();

            foreach (var r in roles)
            {
                _context.OrganizationMembers.Add(new OrganizationMember
                {
                    MemberId = member.Id,
                    OrganizationStructureId = r.StructureId,
                    ChurchFunctionRoleId = r.RoleId,
                    IsActive = true,
                    IsDeleted = false
                });
            }

            if (optionalUser != null && optionalSystemRoleId.HasValue)
            {
                optionalUser.MemberId = member.Id;
                _context.Users.Add(optionalUser);
                await _context.SaveChangesAsync();

                _context.UserSystemRoles.Add(new UserSystemRole
                {
                    UserId = optionalUser.Id,
                    SystemRoleId = optionalSystemRoleId.Value,
                    IsDeleted = false
                });
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            _context.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// Actualiza miembro existente, fusiona asignaciones nuevas y crea cuenta User opcional en transacción atómica por fila.
    /// Preserva cargos existentes no listados en la fila y revierte completamente ante cualquier error de persistencia.
    /// </summary>
    public async Task<bool> UpdateMemberAtomicAsync(
        Member member,
        List<MemberRoleAssignmentDto> rolesToMerge,
        User? optionalUser,
        int? optionalSystemRoleId)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var rolesAdded = false;
            _context.Members.Update(member);

            if (rolesToMerge.Count > 0)
            {
                var currentDbRoles = await _context.OrganizationMembers
                    .IgnoreQueryFilters()
                    .Where(x => x.MemberId == member.Id)
                    .ToListAsync();

                foreach (var role in rolesToMerge)
                {
                    var existing = currentDbRoles.FirstOrDefault(x =>
                        x.OrganizationStructureId == role.StructureId &&
                        x.ChurchFunctionRoleId == role.RoleId);

                    if (existing != null)
                    {
                        if (existing.IsDeleted || !existing.IsActive)
                        {
                            existing.IsDeleted = false;
                            existing.IsActive = true;
                            _context.OrganizationMembers.Update(existing);
                            rolesAdded = true;
                        }
                    }
                    else
                    {
                        _context.OrganizationMembers.Add(new OrganizationMember
                        {
                            MemberId = member.Id,
                            OrganizationStructureId = role.StructureId,
                            ChurchFunctionRoleId = role.RoleId,
                            IsActive = true,
                            IsDeleted = false
                        });
                        rolesAdded = true;
                    }
                }
            }

            if (optionalUser != null && optionalSystemRoleId.HasValue)
            {
                optionalUser.MemberId = member.Id;
                _context.Users.Add(optionalUser);
                await _context.SaveChangesAsync();

                _context.UserSystemRoles.Add(new UserSystemRole
                {
                    UserId = optionalUser.Id,
                    SystemRoleId = optionalSystemRoleId.Value,
                    IsDeleted = false
                });
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return rolesAdded;
        }
        catch
        {
            await transaction.RollbackAsync();
            _context.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// Obtiene un miembro por identificador incluyendo registros dados de baja, usuario vinculado y membresías.
    /// </summary>
    public async Task<Member?> GetByIdAsync(int id)
    {
        return await _context.Members
            .IgnoreQueryFilters()
            .AsSplitQuery()
            .Include(x => x.User)
            .Include(x => x.OrganizationMemberships)
                .ThenInclude(om => om.OrganizationStructure)
            .Include(x => x.OrganizationMemberships)
                .ThenInclude(om => om.ChurchFunctionRole)
            .FirstOrDefaultAsync(x => x.Id == id);
    }

    /// <summary>
    /// Verifica si existe otro miembro activo con la misma cédula para entregar un mensaje claro antes del índice único.
    /// </summary>
    public async Task<bool> ExistsActiveDocumentAsync(string document, int? excludeMemberId = null)
    {
        var normalized = document.Trim();
        return await _context.Members
            .AsNoTracking()
            .AnyAsync(m => !m.IsDeleted
                && m.Document == normalized
                && (!excludeMemberId.HasValue || m.Id != excludeMemberId.Value));
    }

    /// <summary>
    /// Resuelve en una sola consulta los nombres legibles de los usuarios que crearon o editaron registros.
    /// Corrige el bug de auditoría vacía evitando consultas N+1 al mapear listados.
    /// </summary>
    public async Task<Dictionary<int, string>> GetAuditUsernamesAsync(IEnumerable<int?> userIds)
    {
        var distinctIds = userIds
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        if (distinctIds.Count == 0)
            return new Dictionary<int, string>();

        return await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(u => u.Member)
            .Where(u => distinctIds.Contains(u.Id))
            .ToDictionaryAsync(
                u => u.Id,
                u => u.Member != null
                    ? $"{u.Member.FirstName} {u.Member.LastName} (@{u.Username})"
                    : u.Username);
    }

    /// <summary>
    /// Resuelve la sede (tipo con IsChurchRoot = true) ascendiendo desde la estructura del líder autenticado.
    /// Soporta la regla "Cero miembros sueltos" sin hardcodear nombres de iglesias.
    /// </summary>
    public async Task<int?> ResolveDefaultChurchStructureIdAsync(int memberId)
    {
        var directStructureId = await _context.OrganizationMembers
            .AsNoTracking()
            .Where(om => om.MemberId == memberId && om.IsActive && !om.IsDeleted)
            .OrderByDescending(om => om.ChurchFunctionRole != null ? om.ChurchFunctionRole.AuthorityLevel : 0)
            .Select(om => (int?)om.OrganizationStructureId)
            .FirstOrDefaultAsync();

        if (!directStructureId.HasValue)
            return null;

        var allNodes = await _context.OrganizationStructures
            .AsNoTracking()
            .Include(s => s.OrganizationType)
            .Where(s => !s.IsDeleted)
            .Select(s => new
            {
                s.Id,
                s.ParentId,
                IsChurchRoot = s.OrganizationType != null && s.OrganizationType.IsChurchRoot
            })
            .ToDictionaryAsync(s => s.Id);

        var visited = new HashSet<int>();
        var currentId = directStructureId.Value;

        while (visited.Add(currentId) && allNodes.TryGetValue(currentId, out var node))
        {
            if (node.IsChurchRoot)
                return node.Id;

            if (!node.ParentId.HasValue)
                break;

            currentId = node.ParentId.Value;
        }

        return directStructureId.Value;
    }

    /// <summary>
    /// Obtiene el ID del cargo base desde SystemSettings (DEFAULT_BASE_ROLE_ID) o el de menor AuthorityLevel activo.
    /// </summary>
    public async Task<int?> ResolveDefaultBaseRoleIdAsync()
    {
        var configuredId = await GetIntSettingAsync("DEFAULT_BASE_ROLE_ID", 0);
        if (configuredId > 0)
        {
            var exists = await _context.ChurchFunctionRoles
                .AsNoTracking()
                .AnyAsync(r => r.Id == configuredId && !r.IsDeleted);
            if (exists)
                return configuredId;
        }

        return await _context.ChurchFunctionRoles
            .AsNoTracking()
            .Where(r => !r.IsDeleted)
            .OrderBy(r => r.AuthorityLevel)
            .Select(r => (int?)r.Id)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Inserta un nuevo miembro junto con sus asignaciones iniciales y recarga las relaciones para el DTO.
    /// </summary>
    public async Task<Member> CreateAsync(Member entity, List<MemberRoleAssignmentDto> roles)
    {
        _context.Members.Add(entity);
        await _context.SaveChangesAsync();

        if (roles.Count > 0)
        {
            foreach (var r in roles)
            {
                _context.OrganizationMembers.Add(new OrganizationMember
                {
                    MemberId = entity.Id,
                    OrganizationStructureId = r.StructureId,
                    ChurchFunctionRoleId = r.RoleId,
                    IsActive = true,
                    IsDeleted = false
                });
            }
            await _context.SaveChangesAsync();
        }

        return await GetByIdAsync(entity.Id) ?? entity;
    }

    /// <summary>
    /// Actualiza datos básicos del miembro y sincroniza inteligentemente sus cargos reciclando soft deletes.
    /// </summary>
    public async Task UpdateAsync(Member entity, List<MemberRoleAssignmentDto> newRoles)
    {
        _context.Members.Update(entity);

        var currentDbRoles = await _context.OrganizationMembers
            .IgnoreQueryFilters()
            .Where(x => x.MemberId == entity.Id)
            .ToListAsync();

        foreach (var newRole in newRoles)
        {
            var existingRole = currentDbRoles.FirstOrDefault(x =>
                x.OrganizationStructureId == newRole.StructureId &&
                x.ChurchFunctionRoleId == newRole.RoleId);

            if (existingRole != null)
            {
                if (existingRole.IsDeleted || !existingRole.IsActive)
                {
                    existingRole.IsDeleted = false;
                    existingRole.IsActive = true;
                    _context.OrganizationMembers.Update(existingRole);
                }
            }
            else
            {
                _context.OrganizationMembers.Add(new OrganizationMember
                {
                    MemberId = entity.Id,
                    OrganizationStructureId = newRole.StructureId,
                    ChurchFunctionRoleId = newRole.RoleId,
                    IsActive = true,
                    IsDeleted = false
                });
            }
        }

        var rolesToDelete = currentDbRoles
            .Where(dbRole => !dbRole.IsDeleted && !newRoles.Any(newR =>
                newR.StructureId == dbRole.OrganizationStructureId &&
                newR.RoleId == dbRole.ChurchFunctionRoleId))
            .ToList();

        foreach (var role in rolesToDelete)
        {
            _context.OrganizationMembers.Remove(role);
        }

        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Da de baja lógica al miembro y desactiva automáticamente su usuario vinculado dentro de una transacción atómica.
    /// Marca IsDeleted = true sin invocar Remove() para no disparar la ruptura en memoria de FKs Restrict en EF Core.
    /// </summary>
    public async Task DeactivateWithUserAsync(Member entity)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();

        if (_context.Entry(entity).State == EntityState.Detached)
            _context.Members.Attach(entity);

        entity.IsDeleted = true;
        _context.Entry(entity).Property(m => m.ExtraData).IsModified = true;
        _context.Entry(entity).Property(m => m.IsDeleted).IsModified = true;

        if (entity.User != null && entity.User.IsActive)
        {
            if (_context.Entry(entity.User).State == EntityState.Detached)
                _context.Users.Attach(entity.User);

            entity.User.IsActive = false;
            _context.Entry(entity.User).Property(u => u.IsActive).IsModified = true;
        }

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    /// <summary>
    /// Persiste cambios simples sobre Member (como ExtraData o reactivación) sin alterar cargos ni usuarios.
    /// </summary>
    public async Task UpdateSimpleAsync(Member entity)
    {
        if (_context.Entry(entity).State == EntityState.Detached)
            _context.Members.Update(entity);

        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Busca un miembro por cédula incluyendo registros dados de baja para soportar carga masiva idempotente.
    /// </summary>
    public async Task<Member?> GetByDocumentAsync(string document)
    {
        var normalized = document.Trim();
        return await _context.Members
            .IgnoreQueryFilters()
            .Include(x => x.User)
            .Include(x => x.OrganizationMemberships)
            .FirstOrDefaultAsync(x => x.Document == normalized);
    }

    /// <summary>
    /// Construye la consulta base de miembros con navegaciones y aplica el recorte RLS descendente cuando corresponde.
    /// </summary>
    private IQueryable<Member>? BuildScopedBaseQuery(List<int>? allowedStructureIds, int? currentMemberId)
    {
        var query = _context.Members
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AsSplitQuery()
            .Include(x => x.User)
            .Include(x => x.OrganizationMemberships)
                .ThenInclude(om => om.OrganizationStructure)
            .Include(x => x.OrganizationMemberships)
                .ThenInclude(om => om.ChurchFunctionRole)
            .AsQueryable();

        if (allowedStructureIds != null)
        {
            if (!currentMemberId.HasValue)
                return null;

            query = query.Where(m => !m.IsDeleted);

            if (allowedStructureIds.Count == 0)
            {
                query = query.Where(m => m.Id == currentMemberId.Value);
            }
            else
            {
                query = query.Where(m =>
                    m.Id == currentMemberId.Value ||
                    m.OrganizationMemberships.Any(om =>
                        !om.IsDeleted && om.IsActive && allowedStructureIds.Contains(om.OrganizationStructureId)));
            }
        }

        return query;
    }

    /// <summary>
    /// Extrae valores no vacíos de la propiedad "category" dentro de un arreglo JSONB de ExtraData.
    /// </summary>
    private static void ExtractCategoriesFromArray(
        JsonElement root,
        string arrayPropertyName,
        HashSet<string> target)
    {
        if (!root.TryGetProperty(arrayPropertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return;

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("category", out var catEl)
                && catEl.ValueKind == JsonValueKind.String)
            {
                var value = catEl.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(value))
                    target.Add(value);
            }
        }
    }
}