using IglesiaBackend.Data;
using IglesiaBackend.Features.RegistryEvents.Dtos;
using Microsoft.EntityFrameworkCore;

namespace IglesiaBackend.Features.RegistryEvents;

/// <summary>
/// Repositorio concreto para la bitácora de reportes enviados (RegistryEvents) y el cálculo de faltantes por reportar.
/// Aplica visibilidad descendente (RLS), valida envíos diarios por formulario y consulta reglas de ventana y calendario desde BD.
/// </summary>
public class RegistryEventRepository
{
    private readonly AppDbContext _context;

    /// <summary>
    /// Inicializa el repositorio con el contexto de base de datos PostgreSQL.
    /// </summary>
    public RegistryEventRepository(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Lista registros activos aplicando aislamiento descendente cuando allowedStructureIds es distinto de null.
    /// </summary>
    public async Task<List<RegistryEvent>> GetAllAsync(List<int>? allowedStructureIds, int? currentMemberId)
    {
        var query = BuildBaseQuery();
        query = await ApplyScopeFilterAsync(query, allowedStructureIds, currentMemberId);

        return await query
            .OrderByDescending(r => r.RegistryDate)
            .ToListAsync();
    }

    /// <summary>
    /// Lista registros activos de un evento específico respetando el aislamiento descendente del usuario autenticado.
    /// </summary>
    public async Task<List<RegistryEvent>> GetByEventAsync(int eventId, List<int>? allowedStructureIds, int? currentMemberId)
    {
        var query = BuildBaseQuery().Where(r => r.EventId == eventId);
        query = await ApplyScopeFilterAsync(query, allowedStructureIds, currentMemberId);

        return await query
            .OrderByDescending(r => r.RegistryDate)
            .ToListAsync();
    }

    /// <summary>
    /// Obtiene un registro activo por identificador cargando evento, formulario, líder y estructura reportada.
    /// </summary>
    public async Task<RegistryEvent?> GetByIdAsync(int id)
    {
        return await _context.RegistryEvents
            .Include(r => r.Event)
                .ThenInclude(e => e!.OrganizationStructure)
            .Include(r => r.RecordType)
            .Include(r => r.Leader)
            .Include(r => r.OrganizationStructure)
            .FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted);
    }

    /// <summary>
    /// Consulta los metadatos básicos de un evento activo para validar existencia, BOLA y regla de envío único diario.
    /// </summary>
    public async Task<(bool Exists, bool AllowMultipleSubmissionsPerDay, int? OrganizationStructureId)> GetEventInfoAsync(int eventId)
    {
        var ev = await _context.Events
            .AsNoTracking()
            .Where(e => e.Id == eventId && !e.IsDeleted)
            .Select(e => new { e.AllowMultipleSubmissionsPerDay, e.OrganizationStructureId })
            .FirstOrDefaultAsync();

        return ev == null
            ? (false, false, null)
            : (true, ev.AllowMultipleSubmissionsPerDay, ev.OrganizationStructureId);
    }

    /// <summary>
    /// Verifica que la plantilla de formulario solicitada esté activa y vinculada al evento indicado.
    /// </summary>
    public async Task<bool> IsRecordTypeLinkedToEventAsync(int eventId, int recordTypeId)
    {
        return await _context.EventRecordTypes
            .AsNoTracking()
            .AnyAsync(ert => ert.EventId == eventId
                && ert.RecordTypeId == recordTypeId
                && !ert.IsDeleted
                && ert.RecordType != null
                && !ert.RecordType.IsDeleted);
    }

    /// <summary>
    /// Verifica en una query sargable (índice ix_registry_events_submission_lookup) si el líder ya envió ese formulario hoy.
    /// </summary>
    public async Task<bool> HasLeaderSubmittedTodayAsync(int eventId, int recordTypeId, int leaderId)
    {
        var todayUtc = DateTime.UtcNow.Date;
        var tomorrowUtc = todayUtc.AddDays(1);

        return await _context.RegistryEvents
            .AsNoTracking()
            .AnyAsync(r => r.EventId == eventId
                && r.RecordTypeId == recordTypeId
                && r.LeaderId == leaderId
                && !r.IsDeleted
                && r.RegistryDate >= todayUtc
                && r.RegistryDate < tomorrowUtc);
    }

    /// <summary>
    /// Resuelve la estructura más específica del líder que coincide con el targeting del formulario enviado.
    /// Permite etiquetar correctamente PDFs y reportes cuando el cliente no especifica OrganizationStructureId.
    /// </summary>
    public async Task<int?> ResolveStructureForLeaderAndFormAsync(int leaderId, int recordTypeId)
    {
        var targeting = await _context.RecordTypes
            .AsNoTracking()
            .Where(rt => rt.Id == recordTypeId && !rt.IsDeleted)
            .Select(rt => new { rt.TargetOrganizationTypeId, rt.TargetFunctionRoleId })
            .FirstOrDefaultAsync();

        var memberships = await _context.OrganizationMembers
            .AsNoTracking()
            .Where(om => om.MemberId == leaderId && om.IsActive && !om.IsDeleted)
            .Select(om => new
            {
                om.OrganizationStructureId,
                om.ChurchFunctionRoleId,
                OrganizationTypeId = om.OrganizationStructure != null ? (int?)om.OrganizationStructure.OrganizationTypeId : null,
                AuthorityLevel = om.ChurchFunctionRole != null ? om.ChurchFunctionRole.AuthorityLevel : 0
            })
            .ToListAsync();

        if (memberships.Count == 0)
            return null;

        if (targeting != null)
        {
            var exactMatch = memberships
                .Where(m =>
                    (targeting.TargetFunctionRoleId == null || m.ChurchFunctionRoleId == targeting.TargetFunctionRoleId.Value) &&
                    (targeting.TargetOrganizationTypeId == null || m.OrganizationTypeId == targeting.TargetOrganizationTypeId.Value))
                .OrderByDescending(m => m.AuthorityLevel)
                .FirstOrDefault();

            if (exactMatch != null)
                return exactMatch.OrganizationStructureId;
        }

        return memberships
            .OrderByDescending(m => m.AuthorityLevel)
            .First().OrganizationStructureId;
    }

    /// <summary>
    /// Verifica si un líder pertenece actualmente a alguna de las estructuras dentro de la rama autorizada (anti-BOLA).
    /// </summary>
    public async Task<bool> IsLeaderInStructuresAsync(int leaderId, List<int> allowedStructureIds)
    {
        if (allowedStructureIds.Count == 0)
            return false;

        return await _context.OrganizationMembers
            .AsNoTracking()
            .AnyAsync(om => om.MemberId == leaderId
                && om.IsActive
                && !om.IsDeleted
                && allowedStructureIds.Contains(om.OrganizationStructureId));
    }

    /// <summary>
    /// Lee desde SystemSettings las horas permitidas para editar un reporte después de su envío (REPORT_EDIT_WINDOW_HOURS).
    /// </summary>
    public async Task<int> GetReportEditWindowHoursAsync()
    {
        var rawValue = await _context.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == "REPORT_EDIT_WINDOW_HOURS")
            .Select(s => s.Value)
            .FirstOrDefaultAsync();

        return int.TryParse(rawValue, out var hours) && hours >= 0 ? hours : 24;
    }

    /// <summary>
    /// Lee desde SystemSettings el día de inicio de semana (1 = Lunes, 7 = Domingo) para cortes semanales de cumplimiento.
    /// </summary>
    public async Task<DayOfWeek> GetFirstDayOfWeekAsync()
    {
        var rawValue = await _context.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == "FIRST_DAY_OF_WEEK")
            .Select(s => s.Value)
            .FirstOrDefaultAsync();

        return rawValue == "7" ? DayOfWeek.Sunday : DayOfWeek.Monday;
    }

    /// <summary>
    /// Calcula el cumplimiento semanal y la lista de líderes/estructuras faltantes por reportar dentro del alcance dado.
    /// Considera cumplidos tanto los reportes normales como las justificaciones de "No hubo reunión" y soporta co-líderes.
    /// </summary>
    public async Task<MissingReportsSummaryDto> GetMissingReportsSummaryAsync(
        DateTime weekStartUtc,
        DateTime weekEndExclusiveUtc,
        int? eventId,
        List<int>? scopeStructureIds)
    {
        var weekEndInclusive = weekStartUtc.AddDays(6);
        var summary = new MissingReportsSummaryDto
        {
            WeekStart = weekStartUtc,
            WeekEnd = weekEndInclusive,
            WeekLabel = $"Semana del {weekStartUtc:dd/MM/yyyy} al {weekEndInclusive:dd/MM/yyyy}"
        };

        if (scopeStructureIds != null && scopeStructureIds.Count == 0)
            return summary;

        var rawEvents = await _context.Events
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.EventRecordTypes)
                .ThenInclude(ert => ert.RecordType)
            .Where(e => !e.IsDeleted
                && (!eventId.HasValue || eventId.Value <= 0 || e.Id == eventId.Value))
            .ToListAsync();

        var candidateEvents = rawEvents
            .Where(e => IsEventActiveForWeek(e, weekStartUtc, weekEndExclusiveUtc)
                && e.EventRecordTypes.Any(ert => !ert.IsDeleted && ert.RecordType != null && !ert.RecordType.IsDeleted))
            .ToList();

        if (candidateEvents.Count == 0)
            return summary;

        var allActiveStructures = await _context.OrganizationStructures
            .AsNoTracking()
            .Where(s => !s.IsDeleted)
            .Select(s => new { s.Id, s.ParentId })
            .ToListAsync();

        var childrenByParent = allActiveStructures
            .Where(s => s.ParentId.HasValue)
            .GroupBy(s => s.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());

        var membershipsQuery = _context.OrganizationMembers
            .AsNoTracking()
            .Where(om => !om.IsDeleted
                && om.IsActive
                && om.Member != null
                && !om.Member.IsDeleted
                && om.OrganizationStructure != null
                && !om.OrganizationStructure.IsDeleted
                && om.ChurchFunctionRole != null
                && !om.ChurchFunctionRole.IsDeleted);

        if (scopeStructureIds != null)
            membershipsQuery = membershipsQuery.Where(om => scopeStructureIds.Contains(om.OrganizationStructureId));

        var memberships = await membershipsQuery
            .Select(om => new
            {
                om.MemberId,
                FirstName = om.Member!.FirstName,
                LastName = om.Member.LastName,
                Phone = om.Member.Phone,
                om.OrganizationStructureId,
                StructureName = om.OrganizationStructure!.Name,
                OrganizationTypeId = om.OrganizationStructure.OrganizationTypeId,
                om.ChurchFunctionRoleId,
                RoleName = om.ChurchFunctionRole!.Name,
                AuthorityLevel = om.ChurchFunctionRole.AuthorityLevel
            })
            .ToListAsync();

        if (memberships.Count == 0)
            return summary;

        var candidateEventIds = candidateEvents.Select(e => e.Id).ToList();
        var weekReports = await _context.RegistryEvents
            .AsNoTracking()
            .Where(r => !r.IsDeleted
                && candidateEventIds.Contains(r.EventId)
                && r.RegistryDate >= weekStartUtc
                && r.RegistryDate < weekEndExclusiveUtc)
            .Select(r => new
            {
                r.EventId,
                r.RecordTypeId,
                r.LeaderId,
                r.OrganizationStructureId,
                r.IsNoMeeting
            })
            .ToListAsync();

        var evaluatedKeys = new HashSet<(int EventId, int RecordTypeId, int StructureId, int MemberId)>();
        var subtreeCache = new Dictionary<int, HashSet<int>>();

        foreach (var ev in candidateEvents)
        {
            HashSet<int>? eventSubtree = null;
            if (ev.OrganizationStructureId.HasValue)
            {
                var rootId = ev.OrganizationStructureId.Value;
                if (!subtreeCache.TryGetValue(rootId, out eventSubtree))
                {
                    eventSubtree = CollectSubtreeIds(rootId, childrenByParent);
                    subtreeCache[rootId] = eventSubtree;
                }
            }

            var activeRecordTypes = ev.EventRecordTypes
                .Where(ert => !ert.IsDeleted && ert.RecordType != null && !ert.RecordType.IsDeleted)
                .Select(ert => ert.RecordType!)
                .GroupBy(rt => rt.Id)
                .Select(g => g.First())
                .ToList();

            foreach (var rt in activeRecordTypes)
            {
                var expectedMemberships = memberships.Where(m =>
                    (eventSubtree == null || eventSubtree.Contains(m.OrganizationStructureId)) &&
                    (rt.TargetOrganizationTypeId == null || m.OrganizationTypeId == rt.TargetOrganizationTypeId.Value) &&
                    (rt.TargetFunctionRoleId.HasValue
                        ? m.ChurchFunctionRoleId == rt.TargetFunctionRoleId.Value
                        : m.AuthorityLevel > 0));

                foreach (var m in expectedMemberships)
                {
                    if (!evaluatedKeys.Add((ev.Id, rt.Id, m.OrganizationStructureId, m.MemberId)))
                        continue;

                    summary.TotalExpected++;

                    var matchedReport = weekReports.FirstOrDefault(r =>
                        r.EventId == ev.Id
                        && r.RecordTypeId == rt.Id
                        && (r.LeaderId == m.MemberId
                            || (r.OrganizationStructureId.HasValue && r.OrganizationStructureId.Value == m.OrganizationStructureId)));

                    if (matchedReport != null)
                    {
                        if (matchedReport.IsNoMeeting)
                            summary.TotalNoMeeting++;
                        else
                            summary.TotalSubmitted++;
                    }
                    else
                    {
                        summary.TotalMissing++;
                        summary.MissingItems.Add(new MissingReportItemDto
                        {
                            EventId = ev.Id,
                            EventName = ev.Name,
                            RecordTypeId = rt.Id,
                            RecordTypeName = rt.Name,
                            MemberId = m.MemberId,
                            LeaderName = $"{m.FirstName} {m.LastName}".Trim(),
                            LeaderPhone = m.Phone,
                            OrganizationStructureId = m.OrganizationStructureId,
                            StructureName = m.StructureName,
                            RoleName = m.RoleName
                        });
                    }
                }
            }
        }

        summary.MissingItems = summary.MissingItems
            .OrderBy(i => i.StructureName)
            .ThenBy(i => i.EventName)
            .ThenBy(i => i.LeaderName)
            .ToList();

        return summary;
    }

    /// <summary>
    /// Inserta un nuevo registro de bitácora y recarga sus navegaciones para retornar el DTO completo.
    /// </summary>
    public async Task<RegistryEvent> AddAsync(RegistryEvent entity)
    {
        _context.RegistryEvents.Add(entity);
        await _context.SaveChangesAsync();

        return await GetByIdAsync(entity.Id) ?? entity;
    }

    /// <summary>
    /// Persiste las modificaciones autorizadas sobre un registro de bitácora existente.
    /// </summary>
    public async Task UpdateAsync(RegistryEvent entity)
    {
        _context.RegistryEvents.Update(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Determina si un evento puntual o recurrente tiene vigencia durante la semana evaluada.
    /// </summary>
    private static bool IsEventActiveForWeek(
        Events.Event ev,
        DateTime weekStartUtc,
        DateTime weekEndExclusiveUtc)
    {
        var eventDate = ev.Date.Date;
        var isRecurring = !string.Equals(ev.RecurrenceType, "NONE", StringComparison.OrdinalIgnoreCase);

        if (!isRecurring)
            return eventDate >= weekStartUtc.Date && eventDate < weekEndExclusiveUtc.Date;

        if (eventDate >= weekEndExclusiveUtc.Date)
            return false;

        if (string.Equals(ev.EndType, "UNTIL_DATE", StringComparison.OrdinalIgnoreCase)
            && ev.EndDate.HasValue
            && ev.EndDate.Value.Date < weekStartUtc.Date)
            return false;

        return true;
    }

    /// <summary>
    /// Recorre en anchura el diccionario de hijos para obtener todos los IDs del sub-árbol de una estructura.
    /// </summary>
    private static HashSet<int> CollectSubtreeIds(
        int rootId,
        Dictionary<int, List<int>> childrenByParent)
    {
        var result = new HashSet<int> { rootId };
        var queue = new Queue<int>();
        queue.Enqueue(rootId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenByParent.TryGetValue(current, out var children))
                continue;

            foreach (var childId in children)
            {
                if (result.Add(childId))
                    queue.Enqueue(childId);
            }
        }

        return result;
    }

    /// <summary>
    /// Construye la consulta base sin tracking con todas las navegaciones necesarias para el DTO de bitácora.
    /// </summary>
    private IQueryable<RegistryEvent> BuildBaseQuery()
    {
        return _context.RegistryEvents
            .AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.Event)
                .ThenInclude(e => e!.OrganizationStructure)
            .Include(r => r.RecordType)
            .Include(r => r.Leader)
            .Include(r => r.OrganizationStructure)
            .Where(r => !r.IsDeleted);
    }

    /// <summary>
    /// Aplica el filtro de visibilidad descendente reutilizando la lista BFS de estructuras permitidas.
    /// </summary>
    private async Task<IQueryable<RegistryEvent>> ApplyScopeFilterAsync(
        IQueryable<RegistryEvent> query,
        List<int>? allowedStructureIds,
        int? currentMemberId)
    {
        if (allowedStructureIds == null)
            return query;

        if (!currentMemberId.HasValue)
            return query.Where(_ => false);

        if (allowedStructureIds.Count == 0)
            return query.Where(r => r.LeaderId == currentMemberId.Value);

        var validLeaderIds = await _context.OrganizationMembers
            .AsNoTracking()
            .Where(om => om.IsActive && !om.IsDeleted && allowedStructureIds.Contains(om.OrganizationStructureId))
            .Select(om => om.MemberId)
            .Distinct()
            .ToListAsync();

        return query.Where(x =>
            x.LeaderId == currentMemberId.Value ||
            (x.OrganizationStructureId.HasValue && allowedStructureIds.Contains(x.OrganizationStructureId.Value)) ||
            (!x.OrganizationStructureId.HasValue && x.Event != null && x.Event.OrganizationStructureId.HasValue && allowedStructureIds.Contains(x.Event.OrganizationStructureId.Value)) ||
            (!x.OrganizationStructureId.HasValue && validLeaderIds.Contains(x.LeaderId)));
    }
}