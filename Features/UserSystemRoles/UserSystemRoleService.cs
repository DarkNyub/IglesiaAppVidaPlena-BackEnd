using IglesiaBackend.Features.UserSystemRoles.DTOs;
using IglesiaBackend.Shared.Extensions;

namespace IglesiaBackend.Features.UserSystemRoles;

/// <summary>
/// Servicio de lógica de negocio para asignaciones de roles técnicos a usuarios del sistema.
/// Garantiza la unicidad del SuperAdmin activo, evita duplicados y absorbe el mapeo directo a DTO.
/// </summary>
public class UserSystemRoleService
{
    private readonly UserSystemRoleRepository _repository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el servicio inyectando el repositorio concreto y el accesor HTTP para identidad del actor.
    /// </summary>
    public UserSystemRoleService(
        UserSystemRoleRepository repository,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Lista todas las asignaciones de roles proyectadas al DTO de lectura.
    /// </summary>
    public async Task<List<UserSystemRolDto>> GetAllAsync()
    {
        var entities = await _repository.GetAllAsync();
        return entities.Select(MapToDto).ToList();
    }

    /// <summary>
    /// Obtiene una asignación específica por su identificador o null si no existe.
    /// </summary>
    public async Task<UserSystemRolDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        return entity == null ? null : MapToDto(entity);
    }

    /// <summary>
    /// Crea una asignación usuario-rol validando que el rol esté activo, no exista duplicado y no haya otro SuperAdmin activo.
    /// </summary>
    public async Task<UserSystemRolDto> CreateAsync(UserSystemRolCreateUpdateDto dto)
    {
        await ValidateAssignmentAsync(dto.UserId, dto.SystemRoleId, excludeId: null);

        var entity = new UserSystemRole
        {
            UserId = dto.UserId,
            SystemRoleId = dto.SystemRoleId
        };

        await _repository.CreateAsync(entity);
        return MapToDto(entity);
    }

    /// <summary>
    /// Actualiza una asignación protegiendo al SuperAdmin actual contra auto-degradación o duplicación de rol.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, UserSystemRolCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        var wasSuperAdmin = IsSuperAdminRoleName(entity.SystemRole?.Name);
        var targetRoleName = await _repository.GetActiveSystemRoleNameAsync(dto.SystemRoleId);
        if (string.IsNullOrWhiteSpace(targetRoleName))
            throw new InvalidOperationException("El rol del sistema seleccionado no existe o está inactivo.");

        var willBeSuperAdmin = IsSuperAdminRoleName(targetRoleName);

        if (wasSuperAdmin && (!willBeSuperAdmin || entity.UserId != dto.UserId))
        {
            var currentUserId = _httpContextAccessor.HttpContext?.GetUserId();
            if (currentUserId.HasValue && entity.UserId == currentUserId.Value)
                throw new InvalidOperationException("El SuperAdmin no puede removerse ni transferir su propio rol de SuperAdmin.");

            if (!await _repository.HasOtherActiveSuperAdminAsync(excludeUserId: entity.UserId))
                throw new InvalidOperationException("No se puede modificar esta asignación porque dejaría el sistema sin un SuperAdmin activo.");
        }

        await ValidateAssignmentAsync(dto.UserId, dto.SystemRoleId, excludeId: id);

        entity.UserId = dto.UserId;
        entity.SystemRoleId = dto.SystemRoleId;

        await _repository.UpdateAsync(entity);
        return true;
    }

    /// <summary>
    /// Elimina lógicamente una asignación impidiendo retirar el rol al único SuperAdmin activo de la instancia.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        if (IsSuperAdminRoleName(entity.SystemRole?.Name))
        {
            var currentUserId = _httpContextAccessor.HttpContext?.GetUserId();
            if (currentUserId.HasValue && entity.UserId == currentUserId.Value)
                throw new InvalidOperationException("El SuperAdmin no puede eliminar su propio rol.");

            if (!await _repository.HasOtherActiveSuperAdminAsync(excludeUserId: entity.UserId))
                throw new InvalidOperationException("No se puede eliminar el rol del único SuperAdmin activo del sistema.");
        }

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Restaura una asignación previamente eliminada verificando que el rol siga activo y no duplique al SuperAdmin.
    /// </summary>
    public async Task<bool> RestoreAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        await ValidateAssignmentAsync(entity.UserId, entity.SystemRoleId, excludeId: id);

        entity.IsDeleted = false;
        await _repository.UpdateAsync(entity);
        return true;
    }

    /// <summary>
    /// Valida existencia activa del rol, ausencia de duplicados activos y la regla de un único SuperAdmin activo.
    /// </summary>
    private async Task ValidateAssignmentAsync(int userId, int systemRoleId, int? excludeId)
    {
        var roleName = await _repository.GetActiveSystemRoleNameAsync(systemRoleId);
        if (string.IsNullOrWhiteSpace(roleName))
            throw new InvalidOperationException("El rol del sistema seleccionado no existe o está inactivo.");

        if (await _repository.ExistsActiveAssignmentAsync(userId, systemRoleId, excludeId))
            throw new InvalidOperationException("El usuario ya tiene asignado este rol del sistema.");

        if (IsSuperAdminRoleName(roleName) && await _repository.HasOtherActiveSuperAdminAsync(excludeUserId: userId))
            throw new InvalidOperationException("Solo puede existir un (1) SuperAdmin activo en toda la instancia.");
    }

    /// <summary>
    /// Determina de forma insensible a mayúsculas si el nombre corresponde al rol SuperAdmin.
    /// </summary>
    private static bool IsSuperAdminRoleName(string? roleName) =>
        !string.IsNullOrWhiteSpace(roleName) && roleName.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Proyecta la entidad UserSystemRole al DTO de lectura sin requerir un archivo Mapper separado.
    /// </summary>
    private static UserSystemRolDto MapToDto(UserSystemRole entity) => new()
    {
        Id = entity.Id,
        UserId = entity.UserId,
        UserName = entity.User?.Username ?? string.Empty,
        SystemRoleId = entity.SystemRoleId,
        SystemRoleName = entity.SystemRole?.Name ?? string.Empty,
        IsDeleted = entity.IsDeleted
    };
}