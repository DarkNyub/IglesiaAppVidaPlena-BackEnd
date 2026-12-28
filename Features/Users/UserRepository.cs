using IglesiaBackend.Data;
using IglesiaBackend.Features.UserSystemRoles;
using Microsoft.EntityFrameworkCore;

namespace IglesiaBackend.Features.Users;

/// <summary>
/// Repositorio concreto para consultas y persistencia de cuentas de acceso y sus roles técnicos.
/// Centraliza las validaciones de unicidad, vínculo 1-a-1 con miembros y carga de jerarquía para el login.
/// </summary>
public class UserRepository
{
    private readonly AppDbContext _context;

    /// <summary>
    /// Inicializa el repositorio con el contexto de base de datos PostgreSQL.
    /// </summary>
    public UserRepository(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Lista todos los usuarios (activos e inactivos/borrados) con su miembro y roles técnicos cargados.
    /// </summary>
    public async Task<List<User>> GetAllAsync()
    {
        return await _context.Users
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(u => u.Member)
            .Include(u => u.UserSystemRoles)
                .ThenInclude(usr => usr.SystemRole)
            .OrderBy(u => u.Username)
            .ToListAsync();
    }

    /// <summary>
    /// Obtiene un usuario por identificador incluyendo registros borrados para administración y restauración.
    /// </summary>
    public async Task<User?> GetByIdAsync(int id)
    {
        return await _context.Users
            .IgnoreQueryFilters()
            .Include(u => u.Member)
            .Include(u => u.UserSystemRoles)
                .ThenInclude(usr => usr.SystemRole)
            .FirstOrDefaultAsync(u => u.Id == id);
    }

    /// <summary>
    /// Verifica si existe otro usuario no eliminado con el mismo nombre de usuario sin sensibilidad a mayúsculas.
    /// </summary>
    public async Task<bool> ExistsActiveUsernameAsync(string username, int? excludeUserId = null)
    {
        var normalized = username.Trim().ToLower();
        return await _context.Users
            .AsNoTracking()
            .AnyAsync(u => !u.IsDeleted
                && u.Username.ToLower() == normalized
                && (!excludeUserId.HasValue || u.Id != excludeUserId.Value));
    }

    /// <summary>
    /// Verifica si el miembro existe y se encuentra activo (no eliminado lógicamente) en el directorio.
    /// </summary>
    public async Task<bool> IsMemberActiveAsync(int memberId)
    {
        return await _context.Members
            .AsNoTracking()
            .AnyAsync(m => m.Id == memberId && !m.IsDeleted);
    }

    /// <summary>
    /// Verifica si el miembro ya posee otra cuenta de usuario vinculada (respetando la relación 1-a-1).
    /// </summary>
    public async Task<bool> HasOtherUserForMemberAsync(int memberId, int? excludeUserId = null)
    {
        return await _context.Users
            .AsNoTracking()
            .IgnoreQueryFilters()
            .AnyAsync(u => u.MemberId == memberId
                && (!excludeUserId.HasValue || u.Id != excludeUserId.Value));
    }

    /// <summary>
    /// Resuelve los nombres de los roles técnicos activos correspondientes a los IDs solicitados.
    /// Permite rechazar roles inexistentes u obsoletos sin hardcodear identificadores numéricos.
    /// </summary>
    public async Task<Dictionary<int, string>> GetActiveRoleNamesByIdsAsync(List<int> roleIds)
    {
        if (roleIds.Count == 0)
            return new Dictionary<int, string>();

        return await _context.SystemRoles
            .AsNoTracking()
            .Where(r => !r.IsDeleted && roleIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Name);
    }

    /// <summary>
    /// Comprueba si existe otro usuario activo con rol SuperAdmin distinto al usuario excluido.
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
    /// Lee desde SystemSettings el umbral mínimo de AuthorityLevel que habilita acceso a reportes a un Lider.
    /// </summary>
    public async Task<int> GetMinAuthorityLevelReportsAsync()
    {
        var rawValue = await _context.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == "MIN_AUTHORITY_LEVEL_REPORTS")
            .Select(s => s.Value)
            .FirstOrDefaultAsync();

        return int.TryParse(rawValue, out var level) ? level : 80;
    }

    /// <summary>
    /// Inserta un nuevo usuario con sus roles y recarga las relaciones para devolver el DTO completo.
    /// </summary>
    public async Task<User> AddAsync(User entity)
    {
        _context.Users.Add(entity);
        await _context.SaveChangesAsync();

        return await GetByIdAsync(entity.Id) ?? entity;
    }

    /// <summary>
    /// Actualiza los datos del usuario y sincroniza sus roles técnicos reciclando registros en soft delete.
    /// </summary>
    public async Task UpdateAsync(User entity, List<int> newRoleIds)
    {
        _context.Users.Update(entity);

        var allDbRoles = await _context.UserSystemRoles
            .IgnoreQueryFilters()
            .Where(x => x.UserId == entity.Id)
            .ToListAsync();

        foreach (var roleId in newRoleIds)
        {
            var existingRole = allDbRoles.FirstOrDefault(x => x.SystemRoleId == roleId);

            if (existingRole != null)
            {
                if (existingRole.IsDeleted)
                {
                    existingRole.IsDeleted = false;
                    _context.UserSystemRoles.Update(existingRole);
                }
            }
            else
            {
                _context.UserSystemRoles.Add(new UserSystemRole
                {
                    UserId = entity.Id,
                    SystemRoleId = roleId,
                    IsDeleted = false
                });
            }
        }

        var rolesToDelete = allDbRoles
            .Where(dbRole => !newRoleIds.Contains(dbRole.SystemRoleId) && !dbRole.IsDeleted)
            .ToList();

        foreach (var role in rolesToDelete)
        {
            _context.UserSystemRoles.Remove(role);
        }

        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Ejecuta el borrado lógico del usuario mediante el interceptor de auditoría de AppDbContext.
    /// </summary>
    public async Task DeleteAsync(User entity)
    {
        _context.Users.Remove(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Obtiene el usuario para autenticar cargando su miembro (incluso si fue dado de baja) y cargos eclesiásticos.
    /// Permite validar explícitamente en UserService si el miembro sigue activo y calcular su AuthorityLevel máximo.
    /// </summary>
    public async Task<User?> GetForLoginByUsernameAsync(string username)
    {
        var normalized = username.Trim().ToLower();
        return await _context.Users
            .AsNoTracking()
            .IgnoreQueryFilters()
            .AsSplitQuery()
            .Include(u => u.Member)
                .ThenInclude(m => m!.OrganizationMemberships)
                    .ThenInclude(om => om.ChurchFunctionRole)
            .Include(u => u.UserSystemRoles)
                .ThenInclude(usr => usr.SystemRole)
            .Where(u => !u.IsDeleted && u.Username.ToLower() == normalized)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Persiste cambios puntuales de estado o contraseña sin alterar la colección de roles del usuario.
    /// </summary>
    public async Task UpdateSimpleAsync(User entity)
    {
        _context.Users.Update(entity);
        await _context.SaveChangesAsync();
    }
}