using IglesiaBackend.Features.OrganizationStructures;
using IglesiaBackend.Features.RecordTypeFields;
using IglesiaBackend.Shared.Extensions;

namespace IglesiaBackend.Features.Events;

/// <summary>
/// Servicio de negocio para eventos, recurrencia, aislamiento descendente y formularios habilitados por rol.
/// Resuelve el bloqueo diario por par (EventId, RecordTypeId) en consultas por lote sin patrones N+1.
/// </summary>
public class EventService
{
    private readonly EventRepository _repository;
    private readonly OrganizationStructureRepository _orgRepository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el servicio inyectando repositorios concretos y el accesor HTTP para identidad del usuario.
    /// </summary>
    public EventService(
        EventRepository repository,
        OrganizationStructureRepository orgRepository,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _orgRepository = orgRepository;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Lista eventos respetando alcance descendente; para líderes oculta un evento solo si ya completó todos sus formularios del día.
    /// Para Admin/SuperAdmin retorna el catálogo administrativo completo sin ocultar eventos ya reportados hoy.
    /// </summary>
    public async Task<List<EventDto>> GetAllAsync()
    {
        var context = _httpContextAccessor.HttpContext;
        var isAdmin = context?.IsAdminOrSuperAdmin() == true;
        var allowedIds = await GetAllowedStructureIdsAsync();

        var events = await _repository.GetAllAsync(allowedIds, includeDeleted: isAdmin);

        if (!isAdmin)
        {
            var leaderId = context?.GetMemberId();
            if (leaderId.HasValue && events.Count > 0)
            {
                var restrictedEventIds = events
                    .Where(e => !e.AllowMultipleSubmissionsPerDay)
                    .Select(e => e.Id)
                    .ToList();

                if (restrictedEventIds.Count > 0)
                {
                    var allowedFormsByEvent = await _repository.GetAllowedRecordTypeIdsByEventsAsync(restrictedEventIds, leaderId.Value);
                    var submittedPairsToday = await _repository.GetTodaySubmittedRecordTypePairsAsync(leaderId.Value, restrictedEventIds);

                    events = events.Where(ev =>
                    {
                        if (ev.AllowMultipleSubmissionsPerDay)
                            return true;

                        if (!allowedFormsByEvent.TryGetValue(ev.Id, out var allowedFormIds) || allowedFormIds.Count == 0)
                            return false;

                        // El evento sigue visible mientras al líder le falte llenar al menos uno de sus formularios hoy.
                        return allowedFormIds.Any(rtId => !submittedPairsToday.Contains((ev.Id, rtId)));
                    }).ToList();
                }
            }
        }

        return events.Select(EventMapper.ToDto).ToList();
    }

    /// <summary>
    /// Obtiene el detalle de un evento validando que pertenezca al alcance permitido del usuario autenticado (anti-BOLA).
    /// </summary>
    public async Task<EventDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return null;

        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;
        if (!isAdmin)
        {
            if (entity.IsDeleted) return null;

            var allowedIds = await GetAllowedStructureIdsAsync();
            if (entity.OrganizationStructureId.HasValue
                && (allowedIds == null || !allowedIds.Contains(entity.OrganizationStructureId.Value)))
            {
                throw new UnauthorizedAccessException("No tiene permisos para consultar un evento fuera de su rama organizacional.");
            }
        }

        return EventMapper.ToDto(entity);
    }

    /// <summary>
    /// Crea un nuevo evento validando sus reglas de recurrencia y devolviendo el DTO con sede recargada.
    /// </summary>
    public async Task<EventDto> CreateAsync(EventCreateUpdateDto dto)
    {
        Validate(dto);

        var entity = EventMapper.ToEntity(dto);
        var created = await _repository.CreateAsync(entity, dto.RecordTypeIds);
        return EventMapper.ToDto(created);
    }

    /// <summary>
    /// Actualiza un evento existente validando reglas de recurrencia y sincronizando sus formularios asociados.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, EventCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        Validate(dto);

        EventMapper.UpdateEntity(entity, dto);
        await _repository.UpdateAsync(entity, dto.RecordTypeIds);
        return true;
    }

    /// <summary>
    /// Da de baja lógica a un evento.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Restaura un evento previamente eliminado lógicamente.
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
    /// Retorna la lista de formularios permitidos y pendientes para un evento con sus campos activos proyectados a DTO.
    /// Valida BOLA sobre la rama del evento y excluye formularios ya enviados hoy cuando no se permiten múltiples envíos.
    /// </summary>
    public async Task<object?> GetEventFormStructuresAsync(int eventId, string? userRole = null, int? memberId = null)
    {
        var context = _httpContextAccessor.HttpContext;
        var resolvedRole = !string.IsNullOrWhiteSpace(userRole) ? userRole : context?.GetUserRole() ?? string.Empty;
        var resolvedMemberId = memberId ?? context?.GetMemberId();
        var isAdminOrSuper = resolvedRole.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase)
            || resolvedRole.Equals("Admin", StringComparison.OrdinalIgnoreCase);

        var ev = await _repository.GetByIdAsync(eventId);
        if (ev == null || (!isAdminOrSuper && ev.IsDeleted))
            return null;

        if (!isAdminOrSuper && ev.OrganizationStructureId.HasValue)
        {
            var allowedIds = resolvedMemberId.HasValue
                ? await _orgRepository.GetDescendingStructureIdsAsync(resolvedMemberId.Value)
                : new List<int>();

            if (!allowedIds.Contains(ev.OrganizationStructureId.Value))
                throw new UnauthorizedAccessException("No tiene permisos para acceder a los formularios de un evento fuera de su rama.");
        }

        var allowedRecordTypes = await _repository.GetAllowedRecordTypesForEventAsync(eventId, resolvedMemberId, isAdminOrSuper);
        if (allowedRecordTypes.Count == 0)
            return null;

        if (!isAdminOrSuper && !ev.AllowMultipleSubmissionsPerDay && resolvedMemberId.HasValue)
        {
            var submittedToday = await _repository.GetTodaySubmittedRecordTypePairsAsync(resolvedMemberId.Value, new List<int> { eventId });
            allowedRecordTypes = allowedRecordTypes
                .Where(rt => !submittedToday.Contains((eventId, rt.Id)))
                .ToList();

            if (allowedRecordTypes.Count == 0)
                return null;
        }

        return allowedRecordTypes.Select(rt => new
        {
            recordTypeId = rt.Id,
            formName = rt.Name,
            formDescription = rt.Description,
            allowMultipleSubmissionsPerDay = ev.AllowMultipleSubmissionsPerDay,
            fields = rt.Fields
                .Where(f => !f.IsDeleted && f.IsActive)
                .OrderBy(f => f.FieldOrder)
                .Select(RecordTypeFieldMapper.ToDto)
                .ToList()
        }).ToList();
    }

    /// <summary>
    /// Resuelve las estructuras visibles del usuario autenticado (null para Admin/SuperAdmin; lista BFS para Lider).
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
    /// Valida coherencia de recurrencia, días semanales, fecha límite, ocurrencias e intervalo del evento.
    /// </summary>
    private static void Validate(EventCreateUpdateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new ArgumentException("El nombre del evento es obligatorio.");

        if (dto.RecurrenceType == "WEEKLY" && (dto.RecurringDays == null || (int)dto.RecurringDays == 0))
            throw new ArgumentException("Un evento recurrente semanal debe tener al menos un día definido.");

        if (dto.EndType == "UNTIL_DATE" && dto.EndDate == null)
            throw new ArgumentException("Debe especificar una fecha de finalización válida.");

        if (dto.EndType == "AFTER_OCCURRENCES" && (dto.MaxOccurrences == null || dto.MaxOccurrences <= 0))
            throw new ArgumentException("Debe especificar un número máximo de repeticiones válido (mayor a 0).");

        if (dto.RecurrenceType != "NONE" && dto.RecurrenceInterval < 1)
            throw new ArgumentException("El intervalo de repetición debe ser al menos 1.");
    }
}