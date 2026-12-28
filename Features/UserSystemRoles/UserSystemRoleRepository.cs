using IglesiaBackend.Data;
using Microsoft.EntityFrameworkCore;

namespace IglesiaBackend.Features.UserSystemRoles;

/// <summary>
/// Repositorio concreto para persistir y consultar asignaciones entre usuarios y roles técnicos del sistema.
/// Provee consultas de integridad para garantizar un único SuperAdmin activo y evitar asignaciones duplicadas.
/// </summary>
public class UserSystemRoleRepository
{
    private readonly AppDbContext _context;

    /// <summary>
    /// Inicializa el repositorio con el contexto de base de datos PostgreSQL.
    /// </summary>
    public UserSystemRoleRepository(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Obtiene todas las asignaciones de roles (incluyendo borradas lógicamente) con usuario y rol cargados.
    /// </summary>
    public async Task<List<UserSystemRole>> GetAllAsync()
    {
        return await _context.UserSystemRoles
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(x => x.User)
            .Include(x => x.SystemRole)
            .OrderBy(x => x.Id)
            .ToListAsync();
    }

    /// <summary>
    /// Obtiene todas las asignaciones registradas para un usuario específico.
    /// </summary>
    public async Task<List<UserSystemRole>> GetByUserIdAsync(int userId)
    {
        return await _context.UserSystemRoles
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => x.UserId == userId)
            .Include(x => x.SystemRole)
            .ToListAsync();
    }

    /// <summary>
    /// Busca una asignación por identificador incluyendo registros en soft delete para soportar restauración.
    /// </summary>
    public async Task<UserSystemRole?> GetByIdAsync(int id)
    {
        return await _context.UserSystemRoles
            .IgnoreQueryFilters()
            .Include(x => x.User)
            .Include(x => x.SystemRole)
            .FirstOrDefaultAsync(x => x.Id == id);
    }

    /// <summary>
    /// Obtiene el nombre de un rol de sistema activo por ID para validar reglas de negocio sin hardcodear IDs.
    /// </summary>
    public async Task<string?> GetActiveSystemRoleNameAsync(int systemRoleId)
    {
        return await _context.SystemRoles
            .AsNoTracking()
            .Where(r => r.Id == systemRoleId && !r.IsDeleted)
            .Select(r => r.Name)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Verifica si ya existe una asignación activa igual para el mismo usuario y rol técnico.
    /// </summary>
    public async Task<bool> ExistsActiveAssignmentAsync(int userId, int systemRoleId, int? excludeId = null)
    {
        return await _context.UserSystemRoles
            .AsNoTracking()
            .AnyAsync(x => !x.IsDeleted
                && x.UserId == userId
                && x.SystemRoleId == systemRoleId
                && (!excludeId.HasValue || x.Id != excludeId.Value));
    }

    /// <summary>
    /// Verifica si existe otro usuario activo con rol SuperAdmin distinto al usuario excluido.
    /// Respalda la regla estricta de negocio de permitir exactamente un (1) SuperAdmin activo por instancia.
    /// </summary>
    public async Task<bool> HasOtherActiveSuperAdminAsync(int? excludeUserId = null)
    {
        return await _context.UserSystemRoles
            .AsNoTracking()
            .AnyAsync(x => !x.IsDeleted
                && x.User != null
                && !x.User.IsDeleted
                && x.User.IsActive
                && x.SystemRole != null
                && !x.SystemRole.IsDeleted
                && x.SystemRole.Name.ToLower() == "superadmin"
                && (!excludeUserId.HasValue || x.UserId != excludeUserId.Value));
    }

    /// <summary>
    /// Inserta una nueva asignación y recarga sus navegaciones para retornar el DTO completo.
    /// </summary>
    public async Task<UserSystemRole> CreateAsync(UserSystemRole entity)
    {
        _context.UserSystemRoles.Add(entity);
        await _context.SaveChangesAsync();

        await _context.Entry(entity).Reference(x => x.User).LoadAsync();
        await _context.Entry(entity).Reference(x => x.SystemRole).LoadAsync();

        return entity;
    }

    /// <summary>
    /// Persiste modificaciones sobre una asignación existente incluyendo restauraciones de soft delete.
    /// </summary>
    public async Task UpdateAsync(UserSystemRole entity)
    {
        _context.UserSystemRoles.Update(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Ejecuta el borrado lógico de la asignación a través del interceptor global de AppDbContext.
    /// </summary>
    public async Task DeleteAsync(UserSystemRole entity)
    {
        _context.UserSystemRoles.Remove(entity);
        await _context.SaveChangesAsync();
    }
}