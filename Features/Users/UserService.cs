using IglesiaBackend.Features.Auth;
using IglesiaBackend.Features.OrganizationStructures;
using IglesiaBackend.Features.Users.Dtos;
using IglesiaBackend.Features.UserSystemRoles;
using IglesiaBackend.Shared.Dtos;
using IglesiaBackend.Shared.Extensions;
using Microsoft.AspNetCore.Identity;

namespace IglesiaBackend.Features.Users;

/// <summary>
/// Servicio de negocio para autenticación, cambio de contraseña y administración segura y paginada de usuarios.
/// Hace cumplir en servidor las reglas de SuperAdmin único, protección frente a Admin, vínculo activo con Member y auditoría legible.
/// </summary>
public class UserService
{
    private readonly UserRepository _repository;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly JwtService _jwtService;
    private readonly OrganizationStructureRepository? _orgRepository;
    private readonly PasswordHasher<User> _passwordHasher = new();

    /// <summary>
    /// Inicializa el servicio con repositorio de usuarios, contexto HTTP, generador JWT y repositorio de estructuras.
    /// </summary>
    public UserService(
        UserRepository repository,
        IHttpContextAccessor httpContextAccessor,
        JwtService jwtService,
        OrganizationStructureRepository? orgRepository = null)
    {
        _repository = repository;
        _httpContextAccessor = httpContextAccessor;
        _jwtService = jwtService;
        _orgRepository = orgRepository;
    }

    /// <summary>
    /// Lista todos los usuarios resolviendo los nombres reales de auditoría desde el mismo conjunto en memoria.
    /// </summary>
    public async Task<List<UserDto>> GetAllAsync()
    {
        var users = await _repository.GetAllAsync();
        var auditUsers = users.ToDictionary(u => u.Id, FormatAuditDisplayName);

        return users.Select(u => UserMapper.ToDto(u, auditUsers)).ToList();
    }

    /// <summary>
    /// Retorna usuarios paginados con filtros de búsqueda, rol, estado y sede (expandiendo sub-árbol descendente).
    /// Lee DEFAULT_PAGE_SIZE desde SystemSettings cuando el cliente no envía tamaño de página explícito.
    /// </summary>
    public async Task<PagedResult<UserDto>> GetPagedAsync(
        string? search = null,
        int? systemRoleId = null,
        string? status = null,
        int? structureId = null,
        string sortBy = "username",
        bool ascending = true,
        int page = 1,
        int? pageSize = null)
    {
        var normalizedPage = page < 1 ? 1 : page;
        var defaultPageSize = await _repository.GetIntSettingAsync("DEFAULT_PAGE_SIZE", 25);
        var resolvedPageSize = Math.Clamp(pageSize ?? defaultPageSize, 5, 100);

        List<int>? filterStructureIds = null;
        if (structureId.HasValue && structureId.Value > 0)
        {
            if (_orgRepository != null)
            {
                var tree = await _orgRepository.GetTreeByIdAsync(structureId.Value);
                filterStructureIds = tree != null
                    ? FlattenTreeIds(tree)
                    : new List<int> { structureId.Value };
            }
            else
            {
                filterStructureIds = new List<int> { structureId.Value };
            }
        }

        var (entities, totalCount) = await _repository.GetPagedAsync(
            search,
            systemRoleId,
            status,
            filterStructureIds,
            sortBy,
            ascending,
            normalizedPage,
            resolvedPageSize);

        var auditIds = entities.SelectMany(u => new[] { u.IdUserCreateAt, u.IdUserUpdateAt });
        var auditUsers = await _repository.GetAuditUsernamesAsync(auditIds);

        return new PagedResult<UserDto>
        {
            Items = entities.Select(u => UserMapper.ToDto(u, auditUsers)).ToList(),
            TotalCount = totalCount,
            Page = normalizedPage,
            PageSize = resolvedPageSize
        };
    }

    /// <summary>
    /// Obtiene el detalle de un usuario específico por identificador con su auditoría legible.
    /// </summary>
    public async Task<UserDto?> GetByIdAsync(int id)
    {
        var user = await _repository.GetByIdAsync(id);
        if (user == null) return null;

        var auditUsers = await _repository.GetAuditUsernamesAsync(new[] { user.IdUserCreateAt, user.IdUserUpdateAt });
        return UserMapper.ToDto(user, auditUsers);
    }

    /// <summary>
    /// Crea una nueva cuenta de acceso validando miembro activo 1-a-1, contraseña obligatoria y reglas de roles.
    /// </summary>
    public async Task<UserDto> CreateAsync(UserCreateUpdateDto dto)
    {
        var normalizedUsername = dto.Username.Trim();
        if (string.IsNullOrWhiteSpace(normalizedUsername))
            throw new InvalidOperationException("El nombre de usuario es obligatorio.");

        if (string.IsNullOrWhiteSpace(dto.Password) || dto.Password.Length < 6)
            throw new InvalidOperationException("Debe asignar una contraseña inicial de al menos 6 caracteres.");

        if (await _repository.ExistsActiveUsernameAsync(normalizedUsername))
            throw new InvalidOperationException("El nombre de usuario ya existe.");

        if (!await _repository.IsMemberActiveAsync(dto.MemberId))
            throw new InvalidOperationException("El miembro seleccionado no existe o está dado de baja.");

        if (await _repository.HasOtherUserForMemberAsync(dto.MemberId))
            throw new InvalidOperationException("Este miembro ya tiene una cuenta de usuario asociada.");

        var distinctRoleIds = (dto.SystemRoleIds ?? new List<int>()).Distinct().ToList();
        await ValidateRequestedRolesAsync(distinctRoleIds, targetUserId: null, willBeActive: dto.IsActive);

        dto.Username = normalizedUsername;
        var entity = UserMapper.ToEntity(dto);
        entity.PasswordHash = _passwordHasher.HashPassword(entity, dto.Password);

        foreach (var roleId in distinctRoleIds)
        {
            entity.UserSystemRoles.Add(new UserSystemRole
            {
                SystemRoleId = roleId
            });
        }

        var created = await _repository.AddAsync(entity);
        var auditUsers = await _repository.GetAuditUsernamesAsync(new[] { created.IdUserCreateAt, created.IdUserUpdateAt });
        return UserMapper.ToDto(created, auditUsers);
    }

    /// <summary>
    /// Actualiza un usuario protegiendo al SuperAdmin frente a Admin y evitando dejar la instancia sin SuperAdmin.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, UserCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        var actorIsSuperAdmin = _httpContextAccessor.HttpContext?.IsSuperAdmin() == true;
        var targetIsSuperAdmin = HasActiveSuperAdminRole(entity);

        if (targetIsSuperAdmin && !actorIsSuperAdmin)
            throw new UnauthorizedAccessException("Solo el SuperAdmin puede modificar la cuenta del SuperAdmin.");

        var normalizedUsername = dto.Username.Trim();
        if (string.IsNullOrWhiteSpace(normalizedUsername))
            throw new InvalidOperationException("El nombre de usuario es obligatorio.");

        if (await _repository.ExistsActiveUsernameAsync(normalizedUsername, excludeUserId: id))
            throw new InvalidOperationException("El nombre de usuario ya existe.");

        if (!await _repository.IsMemberActiveAsync(dto.MemberId))
            throw new InvalidOperationException("El miembro seleccionado no existe o está dado de baja.");

        if (await _repository.HasOtherUserForMemberAsync(dto.MemberId, excludeUserId: id))
            throw new InvalidOperationException("El miembro seleccionado ya está vinculado a otra cuenta.");

        var distinctRoleIds = (dto.SystemRoleIds ?? new List<int>()).Distinct().ToList();
        var requestingSuperAdmin = await ValidateRequestedRolesAsync(distinctRoleIds, targetUserId: id, willBeActive: dto.IsActive);

        if (targetIsSuperAdmin && (!requestingSuperAdmin || !dto.IsActive))
        {
            if (!await _repository.HasOtherActiveSuperAdminAsync(excludeUserId: id))
                throw new InvalidOperationException("No se puede desactivar ni quitar el rol al único SuperAdmin activo del sistema.");
        }

        dto.Username = normalizedUsername;
        UserMapper.UpdateEntity(entity, dto);

        if (!string.IsNullOrWhiteSpace(dto.Password))
        {
            entity.PasswordHash = _passwordHasher.HashPassword(entity, dto.Password);
            entity.MustChangePassword = dto.MustChangePassword;
        }

        await _repository.UpdateAsync(entity, distinctRoleIds);
        return true;
    }

    /// <summary>
    /// Elimina lógicamente un usuario impidiendo auto-eliminación o dejar la instancia sin SuperAdmin activo.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        var currentUserId = _httpContextAccessor.HttpContext?.GetUserId();
        if (currentUserId.HasValue && currentUserId.Value == id)
            throw new InvalidOperationException("No puede eliminar su propia cuenta de usuario.");

        if (HasActiveSuperAdminRole(entity) && !await _repository.HasOtherActiveSuperAdminAsync(excludeUserId: id))
            throw new InvalidOperationException("No se puede eliminar la cuenta del único SuperAdmin activo del sistema.");

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Autentica al usuario validando contraseña, vigencia del usuario y del miembro, y retorna perfil y permisos.
    /// </summary>
    public async Task<LoginResultDto> LoginAsync(LoginDto dto)
    {
        var user = await _repository.GetForLoginByUsernameAsync(dto.Username);
        if (user == null)
            throw new UnauthorizedAccessException("Credenciales inválidas.");

        var verification = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, dto.Password);
        if (verification == PasswordVerificationResult.Failed)
            throw new UnauthorizedAccessException("Credenciales inválidas.");

        if (!user.IsActive)
            throw new InvalidOperationException("Usuario suspendido. Comuníquese con el administrador.");

        if (user.Member == null || user.Member.IsDeleted)
            throw new InvalidOperationException("El miembro asociado se encuentra inactivo. Comuníquese con el administrador.");

        var activeSystemRole = user.UserSystemRoles
            .Where(x => !x.IsDeleted && x.SystemRole != null && !x.SystemRole.IsDeleted)
            .Select(x => x.SystemRole!)
            .OrderBy(r => r.Name.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase) ? 0
                : r.Name.Equals("Admin", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .FirstOrDefault();

        if (activeSystemRole == null)
            throw new InvalidOperationException("La cuenta no tiene un rol de sistema activo asignado.");

        var maxAuthorityLevel = user.Member.OrganizationMemberships
            .Where(om => !om.IsDeleted && om.IsActive && om.ChurchFunctionRole != null && !om.ChurchFunctionRole.IsDeleted)
            .Select(om => om.ChurchFunctionRole!.AuthorityLevel)
            .DefaultIfEmpty(0)
            .Max();

        var minAuthorityLevelReports = await _repository.GetMinAuthorityLevelReportsAsync();
        var isAdminOrSuper = activeSystemRole.Name.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase)
            || activeSystemRole.Name.Equals("Admin", StringComparison.OrdinalIgnoreCase);

        var jwtResult = _jwtService.GenerateToken(user, activeSystemRole);

        return new LoginResultDto
        {
            Token = jwtResult.Token,
            ExpiresAt = jwtResult.ExpiresAt,
            UserId = user.Id,
            MemberId = user.MemberId,
            Username = user.Username,
            SystemRole = activeSystemRole.Name,
            FirstName = user.Member.FirstName,
            LastName = user.Member.LastName,
            PhotoUrl = user.Member.PhotoUrl,
            MustChangePassword = user.MustChangePassword,
            ExtraData = user.Member.ExtraData,
            MaxAuthorityLevel = maxAuthorityLevel,
            MinAuthorityLevelReports = minAuthorityLevelReports,
            CanAccessReports = isAdminOrSuper || maxAuthorityLevel >= minAuthorityLevelReports
        };
    }

    /// <summary>
    /// Cambia la contraseña del usuario autenticado verificando su contraseña actual y apagando MustChangePassword.
    /// </summary>
    public async Task ChangeOwnPasswordAsync(ChangePasswordDto dto)
    {
        var currentUserId = _httpContextAccessor.HttpContext?.GetUserId()
            ?? throw new UnauthorizedAccessException("Sesión inválida.");

        var entity = await _repository.GetByIdAsync(currentUserId);
        if (entity == null || entity.IsDeleted || !entity.IsActive)
            throw new UnauthorizedAccessException("Cuenta no disponible.");

        var verification = _passwordHasher.VerifyHashedPassword(entity, entity.PasswordHash, dto.CurrentPassword);
        if (verification == PasswordVerificationResult.Failed)
            throw new UnauthorizedAccessException("La contraseña actual es incorrecta.");

        if (dto.CurrentPassword == dto.NewPassword)
            throw new InvalidOperationException("La nueva contraseña debe ser diferente a la actual.");

        entity.PasswordHash = _passwordHasher.HashPassword(entity, dto.NewPassword);
        entity.MustChangePassword = false;

        await _repository.UpdateSimpleAsync(entity);
    }

    /// <summary>
    /// Alterna el estado IsActive impidiendo auto-suspensión, cambios de Admin sobre SuperAdmin o reactivar con Member inactivo.
    /// </summary>
    public async Task<bool> ToggleActiveAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null || entity.IsDeleted) return false;

        var currentUserId = _httpContextAccessor.HttpContext?.GetUserId();
        if (currentUserId.HasValue && currentUserId.Value == id)
            throw new InvalidOperationException("No puede suspender su propia cuenta.");

        var actorIsSuperAdmin = _httpContextAccessor.HttpContext?.IsSuperAdmin() == true;
        var targetIsSuperAdmin = HasActiveSuperAdminRole(entity);

        if (targetIsSuperAdmin && !actorIsSuperAdmin)
            throw new UnauthorizedAccessException("Solo el SuperAdmin puede suspender o activar la cuenta del SuperAdmin.");

        var nextActiveState = !entity.IsActive;

        if (!nextActiveState && targetIsSuperAdmin && !await _repository.HasOtherActiveSuperAdminAsync(excludeUserId: id))
            throw new InvalidOperationException("No se puede suspender al único SuperAdmin activo del sistema.");

        if (nextActiveState && (entity.Member == null || entity.Member.IsDeleted))
            throw new InvalidOperationException("No se puede activar el usuario porque el miembro asociado está dado de baja.");

        if (nextActiveState && targetIsSuperAdmin && await _repository.HasOtherActiveSuperAdminAsync(excludeUserId: id))
            throw new InvalidOperationException("Ya existe un SuperAdmin activo en el sistema.");

        entity.IsActive = nextActiveState;
        await _repository.UpdateSimpleAsync(entity);
        return true;
    }

    /// <summary>
    /// Restaura una cuenta eliminada validando que el miembro asociado siga activo y sin duplicar SuperAdmin.
    /// </summary>
    public async Task<bool> RestoreAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        if (entity.Member == null || entity.Member.IsDeleted)
            throw new InvalidOperationException("No se puede restaurar el usuario porque el miembro asociado está dado de baja.");

        if (await _repository.ExistsActiveUsernameAsync(entity.Username, excludeUserId: id))
            throw new InvalidOperationException("Ya existe otro usuario activo con ese nombre de usuario.");

        if (entity.IsActive && HasActiveSuperAdminRole(entity) && await _repository.HasOtherActiveSuperAdminAsync(excludeUserId: id))
            throw new InvalidOperationException("No se puede restaurar porque ya existe un SuperAdmin activo en la instancia.");

        entity.IsDeleted = false;
        await _repository.UpdateSimpleAsync(entity);
        return true;
    }

    /// <summary>
    /// Valida que todos los roles solicitados existan activos, que un Admin no asigne SuperAdmin y la unicidad del SuperAdmin.
    /// </summary>
    private async Task<bool> ValidateRequestedRolesAsync(List<int> roleIds, int? targetUserId, bool willBeActive)
    {
        if (roleIds.Count == 0)
            throw new InvalidOperationException("Debe asignar al menos un rol de sistema.");

        var activeRoleNames = await _repository.GetActiveRoleNamesByIdsAsync(roleIds);
        if (activeRoleNames.Count != roleIds.Count)
            throw new InvalidOperationException("Uno o más roles seleccionados no existen o están obsoletos.");

        var requestingSuperAdmin = activeRoleNames.Values
            .Any(name => name.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase));

        if (requestingSuperAdmin)
        {
            var actorIsSuperAdmin = _httpContextAccessor.HttpContext?.IsSuperAdmin() == true;
            if (!actorIsSuperAdmin)
                throw new UnauthorizedAccessException("Solo el SuperAdmin puede asignar el rol SuperAdmin.");

            if (willBeActive && await _repository.HasOtherActiveSuperAdminAsync(excludeUserId: targetUserId))
                throw new InvalidOperationException("Solo puede existir un (1) SuperAdmin activo en toda la instancia.");
        }

        return requestingSuperAdmin;
    }

    /// <summary>
    /// Aplana un sub-árbol organizacional en memoria a la lista de IDs descendientes para filtrar por sede o red.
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
    /// Construye la etiqueta legible de auditoría combinando nombre completo del miembro y username.
    /// </summary>
    private static string FormatAuditDisplayName(User user)
    {
        return user.Member != null
            ? $"{user.Member.FirstName} {user.Member.LastName} (@{user.Username})"
            : user.Username;
    }

    /// <summary>
    /// Determina si la cuenta posee actualmente una asignación activa del rol SuperAdmin.
    /// </summary>
    private static bool HasActiveSuperAdminRole(User user)
    {
        return user.UserSystemRoles.Any(usr =>
            !usr.IsDeleted
            && usr.SystemRole != null
            && !usr.SystemRole.IsDeleted
            && usr.SystemRole.Name.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase));
    }
}