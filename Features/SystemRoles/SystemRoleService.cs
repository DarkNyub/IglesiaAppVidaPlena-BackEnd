using IglesiaBackend.Features.SystemRoles.Dtos;

namespace IglesiaBackend.Features.SystemRoles;

/// <summary>
/// Servicio de solo lectura para el catálogo de roles técnicos del sistema.
/// Absorbe el mapeo directo a DTO y excluye roles dados de baja u obsoletos.
/// </summary>
public class SystemRoleService
{
    private readonly SystemRoleRepository _repository;

    /// <summary>
    /// Inicializa el servicio inyectando el repositorio concreto de roles del sistema.
    /// </summary>
    public SystemRoleService(SystemRoleRepository repository)
    {
        _repository = repository;
    }

    /// <summary>
    /// Retorna la lista de roles técnicos activos ordenados por identificador para poblar selectores y vistas informativas.
    /// </summary>
    public async Task<List<SystemRoleDto>> GetAllAsync()
    {
        var entities = await _repository.GetAllAsync();
        return entities
            .Where(r => !r.IsDeleted)
            .Select(MapToDto)
            .ToList();
    }

    /// <summary>
    /// Retorna un rol técnico activo por su identificador o null si no existe o fue depurado.
    /// </summary>
    public async Task<SystemRoleDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        return entity == null || entity.IsDeleted ? null : MapToDto(entity);
    }

    /// <summary>
    /// Proyecta la entidad SystemRole al DTO de lectura sin requerir un archivo Mapper independiente.
    /// </summary>
    private static SystemRoleDto MapToDto(SystemRole entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        Description = entity.Description,
        IsDeleted = entity.IsDeleted
    };
}