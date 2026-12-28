using IglesiaBackend.Data;
using Microsoft.EntityFrameworkCore;

namespace IglesiaBackend.Features.OrganizationMembers;

/// <summary>
/// Repositorio concreto para asignaciones entre miembros, estructuras organizacionales y cargos eclesiásticos.
/// Separa lecturas operativas de administrativas y provee consultas de AuthorityLevel y unicidad.
/// </summary>
public class OrganizationMemberRepository
{
    private readonly AppDbContext _context;

    /// <summary>
    /// Inicializa el repositorio con el contexto de base de datos PostgreSQL.
    /// </summary>
    public OrganizationMemberRepository(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Lista asignaciones filtrando por rama permitida y controlando si se incluyen registros en soft delete.
    /// </summary>
    public async Task<List<OrganizationMember>> GetAllAsync(List<int>? allowedStructureIds, bool includeDeleted)
    {
        var query = _context.OrganizationMembers
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(x => x.Member)
            .Include(x => x.ChurchFunctionRole)
            .Include(x => x.OrganizationStructure)
                .ThenInclude(s => s!.OrganizationType)
            .AsQueryable();

        if (!includeDeleted)
            query = query.Where(x => !x.IsDeleted && x.IsActive);

        if (allowedStructureIds != null)
            query = query.Where(x => allowedStructureIds.Contains(x.OrganizationStructureId));

        return await query
            .OrderBy(x => x.OrganizationStructureId)
            .ThenByDescending(x => x.ChurchFunctionRole != null ? x.ChurchFunctionRole.AuthorityLevel : 0)
            .ToListAsync();
    }

    /// <summary>
    /// Obtiene una asignación por identificador incluyendo registros en soft delete para administración y restauración.
    /// </summary>
    public async Task<OrganizationMember?> GetByIdAsync(int id)
    {
        return await _context.OrganizationMembers
            .IgnoreQueryFilters()
            .Include(x => x.Member)
            .Include(x => x.ChurchFunctionRole)
            .Include(x => x.OrganizationStructure)
                .ThenInclude(s => s!.OrganizationType)
            .FirstOrDefaultAsync(x => x.Id == id);
    }

    /// <summary>
    /// Obtiene los miembros asignados a una estructura ordenados por AuthorityLevel descendente.
    /// </summary>
    public async Task<List<OrganizationMember>> GetByStructureAsync(int structureId, bool includeDeleted)
    {
        var query = _context.OrganizationMembers
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => x.OrganizationStructureId == structureId)
            .Include(x => x.Member)
            .Include(x => x.ChurchFunctionRole)
            .Include(x => x.OrganizationStructure)
                .ThenInclude(s => s!.OrganizationType)
            .AsQueryable();

        if (!includeDeleted)
            query = query.Where(x => !x.IsDeleted && x.IsActive && x.Member != null && !x.Member.IsDeleted);

        return await query
            .OrderByDescending(x => x.ChurchFunctionRole != null ? x.ChurchFunctionRole.AuthorityLevel : 0)
            .ThenBy(x => x.Member != null ? x.Member.FirstName : string.Empty)
            .ToListAsync();
    }

    /// <summary>
    /// Obtiene los cargos activos de un miembro ordenados de mayor a menor AuthorityLevel.
    /// </summary>
    public async Task<List<OrganizationMember>> GetByMemberAsync(int memberId, List<int>? allowedStructureIds)
    {
        var query = _context.OrganizationMembers
            .AsNoTracking()
            .Where(x => x.MemberId == memberId && !x.IsDeleted && x.IsActive)
            .Include(x => x.Member)
            .Include(x => x.ChurchFunctionRole)
            .Include(x => x.OrganizationStructure)
                .ThenInclude(s => s!.OrganizationType)
            .AsQueryable();

        if (allowedStructureIds != null)
            query = query.Where(x => allowedStructureIds.Contains(x.OrganizationStructureId));

        return await query
            .OrderByDescending(x => x.ChurchFunctionRole != null ? x.ChurchFunctionRole.AuthorityLevel : 0)
            .ToListAsync();
    }

    /// <summary>
    /// Verifica si ya existe una asignación activa duplicada para la misma terna (miembro, estructura, cargo).
    /// </summary>
    public async Task<bool> ExistsActiveAssignmentAsync(int memberId, int structureId, int roleId, int? excludeId = null)
    {
        return await _context.OrganizationMembers
            .AsNoTracking()
            .AnyAsync(x => !x.IsDeleted
                && x.IsActive
                && x.MemberId == memberId
                && x.OrganizationStructureId == structureId
                && x.ChurchFunctionRoleId == roleId
                && (!excludeId.HasValue || x.Id != excludeId.Value));
    }

    /// <summary>
    /// Obtiene el nivel de autoridad (AuthorityLevel) de un cargo activo para validar el candado jerárquico.
    /// </summary>
    public async Task<int?> GetActiveRoleAuthorityLevelAsync(int churchFunctionRoleId)
    {
        return await _context.ChurchFunctionRoles
            .AsNoTracking()
            .Where(r => r.Id == churchFunctionRoleId && !r.IsDeleted)
            .Select(r => (int?)r.AuthorityLevel)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Calcula el mayor AuthorityLevel activo de un miembro para evaluar qué cargos puede asignar o modificar.
    /// </summary>
    public async Task<int> GetMaxAuthorityLevelForMemberAsync(int memberId)
    {
        var levels = await _context.OrganizationMembers
            .AsNoTracking()
            .Where(om => om.MemberId == memberId
                && om.IsActive
                && !om.IsDeleted
                && om.ChurchFunctionRole != null
                && !om.ChurchFunctionRole.IsDeleted)
            .Select(om => om.ChurchFunctionRole!.AuthorityLevel)
            .ToListAsync();

        return levels.Count == 0 ? 0 : levels.Max();
    }

    /// <summary>
    /// Inserta una asignación organizacional y recarga sus navegaciones para devolver el DTO completo.
    /// </summary>
    public async Task<OrganizationMember> CreateAsync(OrganizationMember entity)
    {
        _context.OrganizationMembers.Add(entity);
        await _context.SaveChangesAsync();

        await _context.Entry(entity).Reference(x => x.Member).LoadAsync();
        await _context.Entry(entity).Reference(x => x.ChurchFunctionRole).LoadAsync();
        await _context.Entry(entity).Reference(x => x.OrganizationStructure).Query()
            .Include(s => s!.OrganizationType).LoadAsync();

        return entity;
    }

    /// <summary>
    /// Persiste modificaciones sobre una asignación organizacional existente.
    /// </summary>
    public async Task UpdateAsync(OrganizationMember entity)
    {
        _context.OrganizationMembers.Update(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Ejecuta el borrado lógico de la asignación mediante el interceptor de AppDbContext.
    /// </summary>
    public async Task DeleteAsync(OrganizationMember entity)
    {
        _context.OrganizationMembers.Remove(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Persiste cambios simples como restauración lógica sin alterar navegaciones relacionadas.
    /// </summary>
    public async Task UpdateSimpleAsync(OrganizationMember entity)
    {
        _context.OrganizationMembers.Update(entity);
        await _context.SaveChangesAsync();
    }
}