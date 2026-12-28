using IglesiaBackend.Data;
using Microsoft.EntityFrameworkCore;

namespace IglesiaBackend.Features.RegistryEvents;

/// <summary>
/// Repositorio concreto para la bitácora de reportes enviados (RegistryEvents).
/// Aplica visibilidad descendente (RLS), valida envíos diarios por formulario y consulta reglas de ventana desde BD.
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