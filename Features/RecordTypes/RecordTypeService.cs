using IglesiaBackend.Features.RecordTypeFields;
using IglesiaBackend.Features.RecordTypes.Dtos;
using IglesiaBackend.Shared.Extensions;

namespace IglesiaBackend.Features.RecordTypes;

/// <summary>
/// Servicio de negocio para el diseño y consulta de plantillas de formularios dinámicos.
/// Garantiza validación estricta de campos enteros/fórmulas al guardar y visibilidad filtrada por rol.
/// </summary>
public class RecordTypeService
{
    private readonly RecordTypeRepository _repository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el servicio inyectando el repositorio concreto y el accesor HTTP.
    /// </summary>
    public RecordTypeService(
        RecordTypeRepository repository,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Lista las plantillas de formularios ocultando registros eliminados cuando el actor no es Admin/SuperAdmin.
    /// </summary>
    public async Task<List<RecordTypeDto>> GetAllAsync()
    {
        var entities = await _repository.GetAllAsync();
        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;

        return entities
            .Where(rt => isAdmin || !rt.IsDeleted)
            .Select(RecordTypeMapper.ToDto)
            .ToList();
    }

    /// <summary>
    /// Obtiene una plantilla por identificador ocultando registros en soft delete a usuarios operativos.
    /// </summary>
    public async Task<RecordTypeDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;

        if (entity == null || (!isAdmin && entity.IsDeleted))
            return null;

        return RecordTypeMapper.ToDto(entity);
    }

    /// <summary>
    /// Crea una nueva plantilla validando nombre obligatorio, tipos permitidos (sin DECIMAL) y fórmulas válidas.
    /// </summary>
    public async Task<RecordTypeDto> CreateAsync(RecordTypeCreateUpdateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new ArgumentException("El nombre del formulario es obligatorio.");

        var fields = dto.Fields ?? new List<RecordTypeFieldCreateUpdateDto>();
        RecordTypeFieldService.ValidateFieldsCollection(fields);

        var entity = RecordTypeMapper.ToEntity(dto);
        await _repository.AddAsync(entity);

        var created = await _repository.GetByIdAsync(entity.Id);
        return RecordTypeMapper.ToDto(created!);
    }

    /// <summary>
    /// Actualiza una plantilla existente validando en bloque sus campos y sincronizándolos con auditoría.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, RecordTypeCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new ArgumentException("El nombre del formulario es obligatorio.");

        var fields = dto.Fields ?? new List<RecordTypeFieldCreateUpdateDto>();
        RecordTypeFieldService.ValidateFieldsCollection(fields);

        RecordTypeMapper.UpdateEntity(entity, dto);
        await _repository.UpdateWithFieldsAsync(entity, fields);
        return true;
    }

    /// <summary>
    /// Da de baja lógica a una plantilla de formulario.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Retorna la estructura del formulario principal asociado a un evento filtrando únicamente campos activos.
    /// </summary>
    public async Task<FormStructureDto?> GetFormStructureForEventAsync(int eventId)
    {
        var recordType = await _repository.GetByEventIdAsync(eventId);
        if (recordType == null) return null;

        return new FormStructureDto
        {
            RecordTypeId = recordType.Id,
            FormName = recordType.Name,
            Fields = recordType.Fields
                .Where(f => !f.IsDeleted && f.IsActive)
                .OrderBy(f => f.FieldOrder)
                .Select(RecordTypeFieldMapper.ToDto)
                .ToList()
        };
    }

    /// <summary>
    /// Restaura una plantilla previamente marcada con borrado lógico.
    /// </summary>
    public async Task<bool> RestoreAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        entity.IsDeleted = false;
        await _repository.UpdateSimpleAsync(entity);
        return true;
    }
}