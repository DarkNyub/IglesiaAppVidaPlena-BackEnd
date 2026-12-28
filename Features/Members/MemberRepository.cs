using IglesiaBackend.Data;
using IglesiaBackend.Features.OrganizationMembers;
using Microsoft.EntityFrameworkCore;

namespace IglesiaBackend.Features.Members;

/// <summary>
/// Repositorio concreto para consultas jerárquicas, persistencia y transacciones de integridad sobre miembros.
/// Aplica visibilidad descendente (RLS), resuelve nombres de auditoría en lote y sincroniza bajas con Users.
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
                return new List<Member>();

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

        return await query
            .OrderBy(m => m.FirstName)
            .ThenBy(m => m.LastName)
            .ToListAsync();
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
        var rawSetting = await _context.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == "DEFAULT_BASE_ROLE_ID")
            .Select(s => s.Value)
            .FirstOrDefaultAsync();

        if (int.TryParse(rawSetting, out var configuredId) && configuredId > 0)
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
            .Include(x => x.OrganizationMemberships)
            .FirstOrDefaultAsync(x => x.Document == normalized);
    }
}