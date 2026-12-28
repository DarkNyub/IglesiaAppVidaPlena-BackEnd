namespace IglesiaBackend.Features.EventRecordTypes;

/// <summary>
/// Servicio de negocio para administrar la relación entre eventos y formularios dinámicos.
/// Absorbe el mapeo directo a DTO y evita asociaciones duplicadas para un mismo evento.
/// </summary>
public class EventRecordTypeService
{
    private readonly EventRecordTypeRepository _repository;

    /// <summary>
    /// Inicializa el servicio inyectando el repositorio concreto de asociaciones evento-formulario.
    /// </summary>
    public EventRecordTypeService(EventRecordTypeRepository repository)
    {
        _repository = repository;
    }

    /// <summary>
    /// Obtiene todas las asociaciones activas proyectadas a su DTO de lectura.
    /// </summary>
    public async Task<List<EventRecordTypeDto>> GetAllAsync()
    {
        var entities = await _repository.GetAllAsync();
        return entities.Select(MapToDto).ToList();
    }

    /// <summary>
    /// Obtiene todos los formularios vinculados a un evento específico.
    /// </summary>
    public async Task<List<EventRecordTypeDto>> GetByEventAsync(int eventId)
    {
        var entities = await _repository.GetByEventAsync(eventId);
        return entities.Select(MapToDto).ToList();
    }

    /// <summary>
    /// Crea la asociación entre un evento y un formulario verificando que no exista previamente.
    /// </summary>
    public async Task<EventRecordTypeDto> CreateAsync(EventRecordTypeCreateUpdateDto dto)
    {
        if (await _repository.ExistsAsync(dto.EventId, dto.RecordTypeId))
            throw new InvalidOperationException("Este formulario ya está asociado al evento seleccionado.");

        var entity = new EventRecordType
        {
            EventId = dto.EventId,
            RecordTypeId = dto.RecordTypeId
        };

        await _repository.AddAsync(entity);
        return MapToDto(entity);
    }

    /// <summary>
    /// Elimina lógicamente una asociación evento-formulario por su identificador.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Proyecta EventRecordType a EventRecordTypeDto sin requerir un archivo Mapper independiente.
    /// </summary>
    private static EventRecordTypeDto MapToDto(EventRecordType entity) => new()
    {
        Id = entity.Id,
        EventId = entity.EventId,
        RecordTypeId = entity.RecordTypeId,
        RecordTypeName = entity.RecordType?.Name ?? string.Empty
    };
}