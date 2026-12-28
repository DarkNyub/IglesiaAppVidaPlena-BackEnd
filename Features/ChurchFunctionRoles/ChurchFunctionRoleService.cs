using IglesiaBackend.Shared.Extensions;

namespace IglesiaBackend.Features.ChurchFunctionRoles;

/// <summary>
/// Servicio de negocio para el catálogo de cargos eclesiásticos ("Múltiples Sombreros").
/// Absorbe el mapeo directo a DTO, valida el rango de AuthorityLevel y filtra visibilidad de inactivos.
/// </summary>
public class ChurchFunctionRoleService
{
    private readonly ChurchFunctionRoleRepository _repository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el servicio con el repositorio concreto y el accesor HTTP para distinguir visibilidad por rol.
    /// </summary>
    public ChurchFunctionRoleService(
        ChurchFunctionRoleRepository repository,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Retorna los cargos ordenados descendentemente por AuthorityLevel filtrando inactivos para roles no administrativos.
    /// </summary>
    public async Task<List<ChurchFunctionRoleDto>> GetAllAsync()
    {
        var entities = await _repository.GetAllAsync();
        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;

        return entities
            .Where(r => isAdmin || !r.IsDeleted)
            .Select(MapToDto)
            .ToList();
    }

    /// <summary>
    /// Obtiene un cargo eclesiástico por identificador ocultando registros borrados a roles no administrativos.
    /// </summary>
    public async Task<ChurchFunctionRoleDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;

        if (entity == null || (!isAdmin && entity.IsDeleted))
            return null;

        return MapToDto(entity);
    }

    /// <summary>
    /// Crea un nuevo cargo eclesiástico validando nombre obligatorio y peso jerárquico dentro del rango permitido.
    /// </summary>
    public async Task<ChurchFunctionRoleDto> CreateAsync(ChurchFunctionRoleCreateUpdateDto dto)
    {
        ValidateDto(dto);

        var entity = new ChurchFunctionRole
        {
            Name = dto.Name.Trim(),
            Description = dto.Description?.Trim(),
            AuthorityLevel = dto.AuthorityLevel
        };

        await _repository.AddAsync(entity);
        return MapToDto(entity);
    }

    /// <summary>
    /// Actualiza un cargo eclesiástico existente validando sus reglas de jerarquía.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, ChurchFunctionRoleCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        ValidateDto(dto);

        entity.Name = dto.Name.Trim();
        entity.Description = dto.Description?.Trim();
        entity.AuthorityLevel = dto.AuthorityLevel;

        await _repository.UpdateAsync(entity);
        return true;
    }

    /// <summary>
    /// Ejecuta el borrado lógico de un cargo eclesiástico.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Restaura un cargo eclesiástico previamente dado de baja lógica.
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
    /// Valida nombre no vacío y AuthorityLevel entre 1 y 100 para sostener el gobierno jerárquico en reportes y tarjetas.
    /// </summary>
    private static void ValidateDto(ChurchFunctionRoleCreateUpdateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new ArgumentException("El nombre del cargo eclesiástico es obligatorio.");

        if (dto.AuthorityLevel < 1 || dto.AuthorityLevel > 100)
            throw new ArgumentException("El nivel de autoridad (AuthorityLevel) debe estar entre 1 y 100.");
    }

    /// <summary>
    /// Proyecta ChurchFunctionRole a ChurchFunctionRoleDto sin requerir un archivo Mapper separado.
    /// </summary>
    private static ChurchFunctionRoleDto MapToDto(ChurchFunctionRole entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        Description = entity.Description,
        AuthorityLevel = entity.AuthorityLevel,
        IsDeleted = entity.IsDeleted
    };
}