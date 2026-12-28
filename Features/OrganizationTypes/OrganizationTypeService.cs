using IglesiaBackend.Shared.Extensions;

namespace IglesiaBackend.Features.OrganizationTypes;

/// <summary>
/// Servicio de negocio para el catálogo de tipos de organización.
/// Absorbe el mapeo directo a DTO, normaliza claves técnicas y protege contra borrado de tipos en uso.
/// </summary>
public class OrganizationTypeService
{
    private readonly OrganizationTypeRepository _repository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el servicio con el repositorio concreto y el accesor HTTP para distinguir visibilidad por rol.
    /// </summary>
    public OrganizationTypeService(
        OrganizationTypeRepository repository,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Retorna los tipos de organización filtrando los borrados lógicamente cuando el usuario no es Admin/SuperAdmin.
    /// </summary>
    public async Task<List<OrganizationTypeDto>> GetAllAsync()
    {
        var list = await _repository.GetAllAsync();
        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;

        return list
            .Where(t => isAdmin || !t.IsDeleted)
            .Select(MapToDto)
            .ToList();
    }

    /// <summary>
    /// Obtiene un tipo de organización por identificador ocultando registros borrados a roles no administrativos.
    /// </summary>
    public async Task<OrganizationTypeDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;

        if (entity == null || (!isAdmin && entity.IsDeleted))
            return null;

        return MapToDto(entity);
    }

    /// <summary>
    /// Crea un nuevo tipo de organización normalizando el nombre y la clave técnica sin espacios.
    /// </summary>
    public async Task<OrganizationTypeDto> CreateAsync(OrganizationTypeCreateUpdateDto dto)
    {
        var normalizedKey = NormalizeKey(dto.Key);
        var normalizedName = dto.Name.Trim();
        if (string.IsNullOrWhiteSpace(normalizedName))
            throw new ArgumentException("El nombre del tipo de organización es obligatorio.");

        var entity = new OrganizationType
        {
            Name = normalizedName,
            Key = normalizedKey,
            Description = dto.Description?.Trim(),
            IsChurchRoot = dto.IsChurchRoot
        };

        await _repository.CreateAsync(entity);
        return MapToDto(entity);
    }

    /// <summary>
    /// Actualiza los atributos de un tipo existente manteniendo normalizada su clave técnica.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, OrganizationTypeCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        var normalizedKey = NormalizeKey(dto.Key);
        var normalizedName = dto.Name.Trim();
        if (string.IsNullOrWhiteSpace(normalizedName))
            throw new ArgumentException("El nombre del tipo de organización es obligatorio.");

        entity.Name = normalizedName;
        entity.Key = normalizedKey;
        entity.Description = dto.Description?.Trim();
        entity.IsChurchRoot = dto.IsChurchRoot;

        await _repository.UpdateAsync(entity);
        return true;
    }

    /// <summary>
    /// Elimina lógicamente el tipo solo si ninguna estructura activa depende actualmente de él.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        if (await _repository.IsInUseAsync(id))
            throw new InvalidOperationException("No se puede eliminar este tipo de organización porque existen estructuras activas que lo están usando.");

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Restaura un tipo de organización previamente dado de baja lógica.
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
    /// Normaliza la clave técnica a mayúsculas reemplazando espacios internos por guiones bajos.
    /// </summary>
    private static string NormalizeKey(string rawKey)
    {
        var normalized = (rawKey ?? string.Empty).Trim().Replace(' ', '_').ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normalized))
            throw new ArgumentException("La clave técnica del tipo de organización es obligatoria.");
        return normalized;
    }

    /// <summary>
    /// Proyecta OrganizationType a OrganizationTypeDto sin requerir un archivo Mapper independiente.
    /// </summary>
    private static OrganizationTypeDto MapToDto(OrganizationType entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        Key = entity.Key,
        Description = entity.Description,
        IsChurchRoot = entity.IsChurchRoot,
        IsDeleted = entity.IsDeleted
    };
}