using IglesiaBackend.Shared.Extensions;
using IglesiaBackend.Shared.Services;

namespace IglesiaBackend.Features.OrganizationStructures;

/// <summary>
/// Servicio de negocio para el árbol de estructuras organizacionales.
/// Aplica aislamiento descendente, prevención de ciclos, clonado limpio de sedes, fotos privadas en R2 y mapeo a DTO.
/// </summary>
public class OrganizationStructureService
{
    private static readonly HashSet<string> LocalOperationalTypeKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "RED",
        "NETWORK",
        "GRUPO_VIDA",
        "LIFE_GROUP",
        "CELULA"
    };

    private readonly OrganizationStructureRepository _repository;
    private readonly CloudflareR2StorageService _storage;
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el servicio con el repositorio de estructuras, almacenamiento Cloudflare R2 y contexto HTTP.
    /// </summary>
    public OrganizationStructureService(
        OrganizationStructureRepository repository,
        CloudflareR2StorageService storage,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _storage = storage;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Lista todas las estructuras para Admin/SuperAdmin o únicamente los nodos activos de la rama descendente del Lider.
    /// </summary>
    public async Task<List<OrganizationStructureDto>> GetAllAsync()
    {
        var list = await _repository.GetAllAsync();
        var allowedIds = await GetAllowedStructureIdsAsync();

        if (allowedIds != null)
        {
            var allowedSet = allowedIds.ToHashSet();
            list = list.Where(s => !s.IsDeleted && allowedSet.Contains(s.Id)).ToList();
        }

        return list.Select(MapToDto).ToList();
    }

    /// <summary>
    /// Retorna las sub-estructuras directas de un nodo padre validando pertenencia a la rama para roles no administrativos.
    /// </summary>
    public async Task<List<OrganizationStructureDto>> GetChildrenAsync(int parentId)
    {
        var allowedIds = await GetAllowedStructureIdsAsync();
        if (allowedIds != null && !allowedIds.Contains(parentId))
            throw new UnauthorizedAccessException("No tiene permisos para consultar sub-estructuras fuera de su rama.");

        var list = await _repository.GetChildrenAsync(parentId);
        if (allowedIds != null)
        {
            var allowedSet = allowedIds.ToHashSet();
            list = list.Where(s => !s.IsDeleted && allowedSet.Contains(s.Id)).ToList();
        }

        return list.Select(MapToDto).ToList();
    }

    /// <summary>
    /// Obtiene una estructura por ID verificando aislamiento descendente para usuarios con rol Lider.
    /// </summary>
    public async Task<OrganizationStructureDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return null;

        var allowedIds = await GetAllowedStructureIdsAsync();
        if (allowedIds != null)
        {
            if (entity.IsDeleted) return null;
            if (!allowedIds.Contains(entity.Id))
                throw new UnauthorizedAccessException("No tiene permisos para consultar una estructura fuera de su rama.");
        }

        return MapToDto(entity);
    }

    /// <summary>
    /// Crea una nueva estructura normalizando su nombre, validando ParentId y subiendo imagen privada a R2 si se adjunta.
    /// </summary>
    public async Task<OrganizationStructureDto> CreateAsync(OrganizationStructureCreateUpdateDto dto)
    {
        var normalizedName = dto.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedName))
            throw new ArgumentException("El nombre de la estructura es obligatorio.");

        var parentId = dto.ParentId.HasValue && dto.ParentId.Value > 0 ? dto.ParentId : null;

        var entity = new OrganizationStructure
        {
            Name = normalizedName,
            Description = dto.Description?.Trim(),
            OrganizationTypeId = dto.OrganizationTypeId,
            ParentId = parentId
        };

        if (!string.IsNullOrEmpty(dto.PhotoBase64))
        {
            entity.PhotoUrl = await _storage.UploadImageAsync(dto.PhotoBase64, "structures", "photo.jpg");
        }

        await _repository.CreateAsync(entity);
        return MapToDto(entity);
    }

    /// <summary>
    /// Actualiza una estructura protegiendo el árbol contra auto-referencias y ciclos con sus propios descendientes.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, OrganizationStructureCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        var normalizedName = dto.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedName))
            throw new ArgumentException("El nombre de la estructura es obligatorio.");

        var parentId = dto.ParentId.HasValue && dto.ParentId.Value > 0 ? dto.ParentId : null;

        if (parentId == id)
            throw new InvalidOperationException("Una estructura no puede ser su propio padre.");

        if (parentId.HasValue && await IsDescendantAsync(id, parentId.Value))
            throw new InvalidOperationException("No se puede mover una estructura debajo de uno de sus propios descendientes.");

        entity.Name = normalizedName;
        entity.Description = dto.Description?.Trim();
        entity.OrganizationTypeId = dto.OrganizationTypeId;
        entity.ParentId = parentId;

        if (!string.IsNullOrEmpty(dto.PhotoBase64))
        {
            entity.PhotoUrl = await _storage.UploadImageAsync(dto.PhotoBase64, "structures", "photo.jpg");
        }

        await _repository.UpdateAsync(entity);
        return true;
    }

    /// <summary>
    /// Da de baja lógica a una estructura únicamente si no tiene sub-estructuras ni miembros activos.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        if (await _repository.HasActiveChildrenAsync(id))
            throw new InvalidOperationException("No se puede eliminar: esta estructura contiene sub-divisiones activas. Debe reasignarlas o eliminarlas primero.");

        if (await _repository.HasActiveMembersAsync(id))
            throw new InvalidOperationException("No se puede eliminar: existen miembros activos asignados a esta estructura. Debe transferirlos primero.");

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Restaura una estructura previamente marcada con borrado lógico.
    /// </summary>
    public async Task<bool> RestoreAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        entity.IsDeleted = false;
        await _repository.UpdateSimpleAsync(entity);
        return true;
    }

    /// <summary>
    /// Clona una estructura y su plantilla hija; si la raíz es una Iglesia/Sede, omite redes y grupos locales específicos.
    /// Evita que nuevas sedes hijas hereden redes operativas propias de la sede principal (ej. Sede Norte).
    /// </summary>
    public async Task<bool> CloneDeepAsync(int id, CloneOrganizationStructureDto cloneDto)
    {
        var newRootName = cloneDto.NewName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(newRootName))
            throw new ArgumentException("Debe indicar el nombre para la nueva estructura clonada.");

        var allActiveNodes = (await _repository.GetAllAsync())
            .Where(s => !s.IsDeleted)
            .ToList();

        var originalRoot = allActiveNodes.FirstOrDefault(s => s.Id == id);
        if (originalRoot == null) return false;

        var childrenByParent = allActiveNodes
            .Where(s => s.ParentId.HasValue)
            .GroupBy(s => s.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var skipLocalOperationalBranches = originalRoot.OrganizationType?.IsChurchRoot == true;

        async Task CloneNodeRecursive(
            OrganizationStructure sourceNode,
            int? newParentId,
            string? overrideName = null,
            string? overrideDescription = null)
        {
            var newNode = new OrganizationStructure
            {
                Name = overrideName ?? sourceNode.Name,
                Description = overrideDescription ?? sourceNode.Description,
                OrganizationTypeId = sourceNode.OrganizationTypeId,
                ParentId = newParentId
            };

            await _repository.CreateAsync(newNode);

            if (!childrenByParent.TryGetValue(sourceNode.Id, out var children))
                return;

            foreach (var child in children)
            {
                if (skipLocalOperationalBranches && IsLocalOperationalBranch(child))
                    continue;

                await CloneNodeRecursive(child, newNode.Id);
            }
        }

        await CloneNodeRecursive(originalRoot, originalRoot.ParentId, newRootName, cloneDto.NewDescription?.Trim());
        return true;
    }

    /// <summary>
    /// Determina si un nodo hijo corresponde a una red o grupo de vida operativo local que no debe heredarse al clonar una sede.
    /// </summary>
    private static bool IsLocalOperationalBranch(OrganizationStructure node)
    {
        var key = node.OrganizationType?.Key?.Trim();
        return !string.IsNullOrWhiteSpace(key) && LocalOperationalTypeKeys.Contains(key);
    }

    /// <summary>
    /// Comprueba si candidateDescendantId cuelga debajo de rootId para evitar referencias circulares al mover nodos.
    /// </summary>
    private async Task<bool> IsDescendantAsync(int rootId, int candidateDescendantId)
    {
        var rootTree = await _repository.GetTreeByIdAsync(rootId);
        if (rootTree == null) return false;

        var stack = new Stack<OrganizationStructure>(rootTree.Children);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node.Id == candidateDescendantId)
                return true;

            foreach (var child in node.Children)
                stack.Push(child);
        }

        return false;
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

        return await _repository.GetDescendingStructureIdsAsync(memberId.Value);
    }

    /// <summary>
    /// Proyecta OrganizationStructure a OrganizationStructureDto sin requerir un archivo Mapper independiente.
    /// </summary>
    private static OrganizationStructureDto MapToDto(OrganizationStructure entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        Description = entity.Description,
        PhotoUrl = entity.PhotoUrl,
        IsDeleted = entity.IsDeleted,
        OrganizationTypeId = entity.OrganizationTypeId,
        OrganizationTypeName = entity.OrganizationType?.Name ?? string.Empty,
        ParentId = entity.ParentId,
        ParentName = entity.Parent?.Name
    };
}