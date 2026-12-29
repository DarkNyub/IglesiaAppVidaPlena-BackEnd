using IglesiaBackend.Features.OrganizationStructures;
using IglesiaBackend.Features.RegistryEvents.Dtos;
using IglesiaBackend.Shared.Extensions;

namespace IglesiaBackend.Features.RegistryEvents;

/// <summary>
/// Servicio de negocio para la bitácora de reportes enviados, justificaciones de "No hubo reunión" y faltantes semanales.
/// Aplica aislamiento descendente (BOLA), bloqueo diario por formulario y ventana de gracia configurable para edición.
/// </summary>
public class RegistryEventService
{
    private readonly RegistryEventRepository _repository;
    private readonly OrganizationStructureRepository _orgRepository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el servicio con los repositorios concretos y el accesor HTTP de identidad.
    /// </summary>
    public RegistryEventService(
        RegistryEventRepository repository,
        OrganizationStructureRepository orgRepository,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _orgRepository = orgRepository;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Lista la bitácora visible para el usuario actual evaluando la bandera CanEdit contra REPORT_EDIT_WINDOW_HOURS.
    /// </summary>
    public async Task<List<RegistryEventDto>> GetAllAsync()
    {
        var (allowedIds, currentMemberId, isSuperAdmin) = await GetScopeAsync();
        var entities = await _repository.GetAllAsync(allowedIds, currentMemberId);
        var windowHours = await _repository.GetReportEditWindowHoursAsync();

        return entities
            .Select(e => RegistryEventMapper.ToDto(e, CanUserEdit(e, currentMemberId, isSuperAdmin, windowHours)))
            .ToList();
    }

    /// <summary>
    /// Lista los registros de un evento específico aplicando aislamiento descendente y permiso de edición.
    /// </summary>
    public async Task<List<RegistryEventDto>> GetByEventAsync(int eventId)
    {
        var (allowedIds, currentMemberId, isSuperAdmin) = await GetScopeAsync();
        var entities = await _repository.GetByEventAsync(eventId, allowedIds, currentMemberId);
        var windowHours = await _repository.GetReportEditWindowHoursAsync();

        return entities
            .Select(e => RegistryEventMapper.ToDto(e, CanUserEdit(e, currentMemberId, isSuperAdmin, windowHours)))
            .ToList();
    }

    /// <summary>
    /// Calcula la Lista de Faltantes por Reportar para la semana de referenceDate respetando FIRST_DAY_OF_WEEK y RLS.
    /// Bloquea consultas sobre estructuras ajenas a la rama descendente del líder autenticado (anti-BOLA).
    /// </summary>
    public async Task<MissingReportsSummaryDto> GetMissingReportsAsync(
        DateTime? referenceDate = null,
        int? eventId = null,
        int? structureId = null)
    {
        var (allowedIds, _, _) = await GetScopeAsync();

        List<int>? effectiveScopeIds = allowedIds;

        if (structureId.HasValue && structureId.Value > 0)
        {
            var requestedTree = await _orgRepository.GetTreeByIdAsync(structureId.Value);
            var requestedSubtreeIds = requestedTree != null
                ? FlattenTreeIds(requestedTree)
                : new List<int> { structureId.Value };

            if (allowedIds != null)
            {
                var allowedSet = allowedIds.ToHashSet();
                var intersection = requestedSubtreeIds.Where(id => allowedSet.Contains(id)).ToList();

                if (intersection.Count == 0)
                    throw new UnauthorizedAccessException("No tiene permisos para consultar faltantes de una estructura fuera de su rama.");

                effectiveScopeIds = intersection;
            }
            else
            {
                effectiveScopeIds = requestedSubtreeIds;
            }
        }

        var firstDayOfWeek = await _repository.GetFirstDayOfWeekAsync();
        var refDateUtc = (referenceDate?.Date ?? DateTime.UtcNow.Date);
        var diff = (7 + (refDateUtc.DayOfWeek - firstDayOfWeek)) % 7;
        var weekStartUtc = DateTime.SpecifyKind(refDateUtc.AddDays(-diff), DateTimeKind.Utc);
        var weekEndExclusiveUtc = DateTime.SpecifyKind(weekStartUtc.AddDays(7), DateTimeKind.Utc);

        return await _repository.GetMissingReportsSummaryAsync(
            weekStartUtc,
            weekEndExclusiveUtc,
            eventId,
            effectiveScopeIds);
    }

    /// <summary>
    /// Obtiene un registro por ID verificando que pertenezca al usuario o a su rama descendente (anti-BOLA).
    /// </summary>
    public async Task<RegistryEventDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return null;

        var (allowedIds, currentMemberId, isSuperAdmin) = await GetScopeAsync();
        if (allowedIds != null)
        {
            var isOwn = currentMemberId.HasValue && entity.LeaderId == currentMemberId.Value;
            var inStructure = entity.OrganizationStructureId.HasValue && allowedIds.Contains(entity.OrganizationStructureId.Value);
            var inEventStructure = !entity.OrganizationStructureId.HasValue
                && entity.Event?.OrganizationStructureId.HasValue == true
                && allowedIds.Contains(entity.Event.OrganizationStructureId.Value);
            var inBranchLeader = !entity.OrganizationStructureId.HasValue
                && await _repository.IsLeaderInStructuresAsync(entity.LeaderId, allowedIds);

            if (!isOwn && !inStructure && !inEventStructure && !inBranchLeader)
                throw new UnauthorizedAccessException("No tiene permisos para consultar un reporte fuera de su rama organizacional.");
        }

        var windowHours = await _repository.GetReportEditWindowHoursAsync();
        return RegistryEventMapper.ToDto(entity, CanUserEdit(entity, currentMemberId, isSuperAdmin, windowHours));
    }

    /// <summary>
    /// Crea un registro de bitácora validando evento, vínculo de formulario, bloqueo diario por par y motivo si no hubo reunión.
    /// </summary>
    public async Task<RegistryEventDto> CreateAsync(RegistryEventCreateUpdateDto dto)
    {
        var context = _httpContextAccessor.HttpContext;
        var leaderId = context?.GetMemberId()
            ?? throw new UnauthorizedAccessException("El usuario autenticado no tiene un perfil de miembro asociado.");

        var isAdminOrSuper = context?.IsAdminOrSuperAdmin() == true;
        var isSuperAdmin = context?.IsSuperAdmin() == true;

        ValidatePayload(dto);

        var (eventExists, allowMultiplePerDay, eventStructureId) = await _repository.GetEventInfoAsync(dto.EventId);
        if (!eventExists)
            throw new InvalidOperationException("El evento seleccionado no existe o está inactivo.");

        if (!await _repository.IsRecordTypeLinkedToEventAsync(dto.EventId, dto.RecordTypeId))
            throw new InvalidOperationException("El formulario seleccionado no está asociado a este evento.");

        List<int>? allowedIds = null;
        if (!isAdminOrSuper)
        {
            allowedIds = await _orgRepository.GetDescendingStructureIdsAsync(leaderId);
            if (eventStructureId.HasValue && !allowedIds.Contains(eventStructureId.Value))
                throw new UnauthorizedAccessException("No tiene permisos para reportar sobre un evento fuera de su rama organizacional.");

            if (dto.OrganizationStructureId.HasValue && !allowedIds.Contains(dto.OrganizationStructureId.Value))
                throw new UnauthorizedAccessException("La estructura indicada está fuera de su rama organizacional.");

            if (!allowMultiplePerDay && await _repository.HasLeaderSubmittedTodayAsync(dto.EventId, dto.RecordTypeId, leaderId))
                throw new InvalidOperationException("Ya enviaste este formulario para este evento el día de hoy.");
        }

        var resolvedStructureId = dto.OrganizationStructureId
            ?? eventStructureId
            ?? await _repository.ResolveStructureForLeaderAndFormAsync(leaderId, dto.RecordTypeId);

        var entity = RegistryEventMapper.ToEntity(dto, leaderId, resolvedStructureId);
        var created = await _repository.AddAsync(entity);

        var windowHours = await _repository.GetReportEditWindowHoursAsync();
        return RegistryEventMapper.ToDto(created, CanUserEdit(created, leaderId, isSuperAdmin, windowHours));
    }

    /// <summary>
    /// Edita un registro existente únicamente si el usuario es su autor dentro de la ventana de gracia (o SuperAdmin).
    /// </summary>
    public async Task<bool> UpdateAsync(int id, RegistryEventCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        ValidatePayload(dto);

        var context = _httpContextAccessor.HttpContext;
        var currentMemberId = context?.GetMemberId();
        var isSuperAdmin = context?.IsSuperAdmin() == true;
        var windowHours = await _repository.GetReportEditWindowHoursAsync();

        var isAuthor = currentMemberId.HasValue && entity.LeaderId == currentMemberId.Value;
        if (!isSuperAdmin && !isAuthor)
            throw new UnauthorizedAccessException("Solo el líder que registró el reporte o el SuperAdmin pueden editarlo.");

        if (!isSuperAdmin && !IsWithinEditWindow(entity.RegistryDate, windowHours))
            throw new InvalidOperationException($"La ventana de edición ({windowHours} horas) ya expiró para este reporte.");

        if (dto.EventId != entity.EventId || dto.RecordTypeId != entity.RecordTypeId)
            throw new InvalidOperationException("No se permite cambiar el evento ni el tipo de formulario de un reporte ya registrado.");

        if (!isSuperAdmin && dto.OrganizationStructureId.HasValue && currentMemberId.HasValue)
        {
            var allowedIds = await _orgRepository.GetDescendingStructureIdsAsync(currentMemberId.Value);
            if (!allowedIds.Contains(dto.OrganizationStructureId.Value))
                throw new UnauthorizedAccessException("La estructura seleccionada está fuera de su rama organizacional.");
        }

        RegistryEventMapper.UpdateEntity(entity, dto, dto.OrganizationStructureId);
        await _repository.UpdateAsync(entity);
        return true;
    }

    /// <summary>
    /// Aplana un sub-árbol organizacional en memoria a su lista de identificadores descendientes.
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
    /// Valida coherencia entre IsNoMeeting, NoMeetingReason y DataJson antes de persistir.
    /// </summary>
    private static void ValidatePayload(RegistryEventCreateUpdateDto dto)
    {
        if (dto.IsNoMeeting)
        {
            if (string.IsNullOrWhiteSpace(dto.NoMeetingReason))
                throw new ArgumentException("Debe indicar el motivo cuando marca que no hubo reunión.");
        }
        else if (dto.DataJson == null)
        {
            throw new ArgumentException("Debe enviar los datos del formulario en DataJson.");
        }
    }

    /// <summary>
    /// Determina si el usuario actual cumple autoría y ventana de gracia para editar el reporte.
    /// </summary>
    private static bool CanUserEdit(RegistryEvent entity, int? currentMemberId, bool isSuperAdmin, int windowHours)
    {
        if (isSuperAdmin) return true;
        if (!currentMemberId.HasValue || entity.LeaderId != currentMemberId.Value) return false;
        return IsWithinEditWindow(entity.RegistryDate, windowHours);
    }

    /// <summary>
    /// Comprueba si el registro continúa dentro de las horas de gracia configuradas en SystemSettings.
    /// </summary>
    private static bool IsWithinEditWindow(DateTime registryDateUtc, int windowHours)
    {
        if (windowHours <= 0) return false;
        var elapsed = DateTime.UtcNow - DateTime.SpecifyKind(registryDateUtc, DateTimeKind.Utc);
        return elapsed.TotalHours <= windowHours;
    }

    /// <summary>
    /// Resuelve el alcance jerárquico y banderas de rol del usuario autenticado usando el BFS compartido.
    /// </summary>
    private async Task<(List<int>? AllowedStructureIds, int? CurrentMemberId, bool IsSuperAdmin)> GetScopeAsync()
    {
        var context = _httpContextAccessor.HttpContext;
        if (context == null) return (new List<int>(), null, false);

        var currentMemberId = context.GetMemberId();
        var isSuperAdmin = context.IsSuperAdmin();

        if (context.IsAdminOrSuperAdmin())
            return (null, currentMemberId, isSuperAdmin);

        if (!currentMemberId.HasValue)
            return (new List<int>(), null, false);

        var allowedIds = await _orgRepository.GetDescendingStructureIdsAsync(currentMemberId.Value);
        return (allowedIds, currentMemberId, false);
    }
}