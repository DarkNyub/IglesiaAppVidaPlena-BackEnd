using IglesiaBackend.Features.OrganizationStructures;
using IglesiaBackend.Shared.Extensions;

namespace IglesiaBackend.Features.OrganizationMembers;

/// <summary>
/// Servicio de negocio para la asignación de cargos eclesiásticos dentro del árbol organizacional.
/// Aplica aislamiento descendente (anti-BOLA), candado jerárquico por AuthorityLevel y mapeo directo a DTO.
/// </summary>
public class OrganizationMemberService
{
    private readonly OrganizationMemberRepository _repository;
    private readonly OrganizationStructureRepository _orgRepository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el servicio inyectando los repositorios concretos y el accesor HTTP.
    /// </summary>
    public OrganizationMemberService(
        OrganizationMemberRepository repository,
        OrganizationStructureRepository orgRepository,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _orgRepository = orgRepository;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Lista las asignaciones visibles según el rol y la rama descendente del usuario autenticado.
    /// </summary>
    public async Task<List<OrganizationMemberDto>> GetAllAsync()
    {
        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;
        var allowedIds = await GetAllowedStructureIdsAsync();

        var list = await _repository.GetAllAsync(allowedIds, includeDeleted: isAdmin);
        return list.Select(MapToDto).ToList();
    }

    /// <summary>
    /// Obtiene una asignación por ID validando que su estructura pertenezca a la rama permitida del usuario.
    /// </summary>
    public async Task<OrganizationMemberDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return null;

        var allowedIds = await GetAllowedStructureIdsAsync();
        if (allowedIds != null)
        {
            if (entity.IsDeleted || !entity.IsActive) return null;

            var currentMemberId = _httpContextAccessor.HttpContext?.GetMemberId();
            var isSelf = currentMemberId.HasValue && entity.MemberId == currentMemberId.Value;

            if (!isSelf && !allowedIds.Contains(entity.OrganizationStructureId))
                throw new UnauthorizedAccessException("No tiene permisos para consultar asignaciones fuera de su rama.");
        }

        return MapToDto(entity);
    }

    /// <summary>
    /// Lista los miembros y cargos de una estructura verificando que pertenezca al alcance del actor.
    /// </summary>
    public async Task<List<OrganizationMemberDto>> GetByStructureAsync(int structureId)
    {
        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;
        var allowedIds = await GetAllowedStructureIdsAsync();

        if (allowedIds != null && !allowedIds.Contains(structureId))
            throw new UnauthorizedAccessException("No tiene permisos para consultar miembros de una estructura fuera de su rama.");

        var list = await _repository.GetByStructureAsync(structureId, includeDeleted: isAdmin);
        return list.Select(MapToDto).ToList();
    }

    /// <summary>
    /// Lista los cargos activos de un miembro validando que el actor sea Admin, el mismo miembro o cubra su rama.
    /// </summary>
    public async Task<List<OrganizationMemberDto>> GetByMemberAsync(int memberId)
    {
        var allowedIds = await GetAllowedStructureIdsAsync();
        var currentMemberId = _httpContextAccessor.HttpContext?.GetMemberId();

        if (allowedIds != null && (!currentMemberId.HasValue || currentMemberId.Value != memberId))
        {
            var scopedList = await _repository.GetByMemberAsync(memberId, allowedIds);
            if (scopedList.Count == 0)
                throw new UnauthorizedAccessException("No tiene permisos para consultar cargos de un miembro fuera de su rama.");

            return scopedList.Select(MapToDto).ToList();
        }

        var list = await _repository.GetByMemberAsync(memberId, allowedStructureIds: null);
        return list.Select(MapToDto).ToList();
    }

    /// <summary>
    /// Crea una asignación validando vigencia del cargo, ausencia de duplicados y candado de AuthorityLevel.
    /// </summary>
    public async Task<OrganizationMemberDto> CreateAsync(OrganizationMemberCreateUpdateDto dto)
    {
        await ValidateHierarchyLockAsync(dto.ChurchFunctionRoleId);

        if (await _repository.ExistsActiveAssignmentAsync(dto.MemberId, dto.OrganizationStructureId, dto.ChurchFunctionRoleId))
            throw new InvalidOperationException("El miembro ya tiene asignado ese mismo cargo activo en esta estructura.");

        var entity = new OrganizationMember
        {
            MemberId = dto.MemberId,
            OrganizationStructureId = dto.OrganizationStructureId,
            ChurchFunctionRoleId = dto.ChurchFunctionRoleId,
            AssignedAt = dto.AssignedAt,
            FinishedAt = dto.FinishedAt,
            IsActive = dto.IsActive
        };

        await _repository.CreateAsync(entity);
        return MapToDto(entity);
    }

    /// <summary>
    /// Actualiza el cargo o vigencia de una asignación verificando candado jerárquico tanto en el cargo actual como en el nuevo.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, OrganizationMemberCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        await ValidateHierarchyLockAsync(entity.ChurchFunctionRoleId);
        await ValidateHierarchyLockAsync(dto.ChurchFunctionRoleId);

        if (dto.IsActive && await _repository.ExistsActiveAssignmentAsync(entity.MemberId, entity.OrganizationStructureId, dto.ChurchFunctionRoleId, excludeId: id))
            throw new InvalidOperationException("El miembro ya tiene otra asignación activa idéntica en esta estructura.");

        entity.ChurchFunctionRoleId = dto.ChurchFunctionRoleId;
        entity.AssignedAt = dto.AssignedAt;
        entity.FinishedAt = dto.FinishedAt;
        entity.IsActive = dto.IsActive;

        await _repository.UpdateAsync(entity);
        return true;
    }

    /// <summary>
    /// Ejecuta el borrado lógico de una asignación organizacional.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Restaura una asignación previamente eliminada verificando que no exista otra activa idéntica.
    /// </summary>
    public async Task<bool> RestoreAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        if (entity.IsActive && await _repository.ExistsActiveAssignmentAsync(entity.MemberId, entity.OrganizationStructureId, entity.ChurchFunctionRoleId, excludeId: id))
            throw new InvalidOperationException("No se puede restaurar: ya existe una asignación activa igual para este miembro.");

        entity.IsDeleted = false;
        await _repository.UpdateSimpleAsync(entity);
        return true;
    }

    /// <summary>
    /// Impide que usuarios distintos de SuperAdmin asignen o modifiquen cargos con AuthorityLevel igual o superior al propio.
    /// </summary>
    private async Task ValidateHierarchyLockAsync(int targetRoleId)
    {
        var targetLevel = await _repository.GetActiveRoleAuthorityLevelAsync(targetRoleId);
        if (!targetLevel.HasValue)
            throw new InvalidOperationException("El cargo eclesiástico seleccionado no existe o está inactivo.");

        var context = _httpContextAccessor.HttpContext;
        if (context == null || context.IsSuperAdmin())
            return;

        var currentMemberId = context.GetMemberId();
        var actorMaxLevel = currentMemberId.HasValue
            ? await _repository.GetMaxAuthorityLevelForMemberAsync(currentMemberId.Value)
            : 0;

        if (actorMaxLevel > 0 && targetLevel.Value >= actorMaxLevel)
            throw new UnauthorizedAccessException("No puede asignar ni modificar un cargo con nivel de autoridad igual o superior al suyo.");
    }

    /// <summary>
    /// Resuelve las estructuras visibles del usuario actual (null para Admin/SuperAdmin; lista BFS para Lider).
    /// </summary>
    private async Task<List<int>?> GetAllowedStructureIdsAsync()
    {
        var context = _httpContextAccessor.HttpContext;
        if (context == null) return new List<int>();
        if (context.IsAdminOrSuperAdmin()) return null;

        var memberId = context.GetMemberId();
        if (!memberId.HasValue) return new List<int>();

        return await _orgRepository.GetDescendingStructureIdsAsync(memberId.Value);
    }

    /// <summary>
    /// Proyecta OrganizationMember a OrganizationMemberDto sin requerir un archivo Mapper independiente.
    /// </summary>
    private static OrganizationMemberDto MapToDto(OrganizationMember entity) => new()
    {
        Id = entity.Id,
        MemberId = entity.MemberId,
        MemberName = entity.Member != null
            ? $"{entity.Member.FirstName} {entity.Member.LastName}"
            : string.Empty,
        OrganizationStructureId = entity.OrganizationStructureId,
        StructureName = entity.OrganizationStructure?.Name ?? string.Empty,
        StructureTypeName = entity.OrganizationStructure?.OrganizationType?.Name ?? string.Empty,
        ChurchFunctionRoleId = entity.ChurchFunctionRoleId,
        RoleName = entity.ChurchFunctionRole?.Name ?? string.Empty,
        AssignedAt = entity.AssignedAt,
        FinishedAt = entity.FinishedAt,
        IsActive = entity.IsActive,
        IsDeleted = entity.IsDeleted
    };
}