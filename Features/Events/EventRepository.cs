using IglesiaBackend.Data;
using IglesiaBackend.Features.EventRecordTypes;
using IglesiaBackend.Features.RecordTypes;
using Microsoft.EntityFrameworkCore;

namespace IglesiaBackend.Features.Events;

/// <summary>
/// Repositorio concreto para eventos, asociaciones de formularios y consultas en bloque de envíos diarios.
/// Evita consultas N+1 aprovechando el índice ix_registry_events_submission_lookup y recarga navegaciones al crear.
/// </summary>
public class EventRepository
{
    private readonly AppDbContext _context;

    /// <summary>
    /// Inicializa el repositorio con el contexto de base de datos PostgreSQL.
    /// </summary>
    public EventRepository(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Lista eventos aplicando aislamiento descendente y filtrando borrados cuando includeDeleted es falso.
    /// </summary>
    public async Task<List<Event>> GetAllAsync(List<int>? allowedStructureIds = null, bool includeDeleted = true)
    {
        var query = _context.Events
            .AsNoTracking()
            .IgnoreQueryFilters()
            .AsSplitQuery()
            .Include(x => x.OrganizationStructure)
            .Include(x => x.EventRecordTypes)
            .AsQueryable();

        if (!includeDeleted)
            query = query.Where(e => !e.IsDeleted);

        if (allowedStructureIds != null)
        {
            query = query.Where(e => e.OrganizationStructureId == null
                || allowedStructureIds.Contains(e.OrganizationStructureId.Value));
        }

        return await query
            .OrderByDescending(e => e.Date)
            .ThenBy(e => e.Name)
            .ToListAsync();
    }

    /// <summary>
    /// Obtiene un evento por identificador incluyendo su estructura propietaria y formularios asociados.
    /// </summary>
    public async Task<Event?> GetByIdAsync(int id)
    {
        return await _context.Events
            .IgnoreQueryFilters()
            .AsSplitQuery()
            .Include(x => x.OrganizationStructure)
            .Include(x => x.EventRecordTypes)
            .FirstOrDefaultAsync(e => e.Id == id);
    }

    /// <summary>
    /// Crea un evento junto con sus asociaciones EventRecordType y recarga OrganizationStructure para el DTO de respuesta.
    /// Corrige el bug donde un evento recién creado con sede se devolvía sin OrganizationStructureName ("Evento Global").
    /// </summary>
    public async Task<Event> CreateAsync(Event entity, List<int> recordTypeIds)
    {
        _context.Events.Add(entity);
        await _context.SaveChangesAsync();

        if (recordTypeIds != null && recordTypeIds.Count > 0)
        {
            foreach (var typeId in recordTypeIds.Distinct())
            {
                _context.EventRecordTypes.Add(new EventRecordType
                {
                    EventId = entity.Id,
                    RecordTypeId = typeId
                });
            }
            await _context.SaveChangesAsync();
        }

        return await GetByIdAsync(entity.Id) ?? entity;
    }

    /// <summary>
    /// Actualiza un evento y sincroniza sus formularios asociados reciclando relaciones en soft delete.
    /// </summary>
    public async Task UpdateAsync(Event entity, List<int> recordTypeIds)
    {
        _context.Events.Update(entity);

        var existingRelations = await _context.EventRecordTypes
            .IgnoreQueryFilters()
            .Where(x => x.EventId == entity.Id)
            .ToListAsync();

        var existingTypeIds = existingRelations.Select(x => x.RecordTypeId).ToList();
        var newTypeIds = (recordTypeIds ?? new List<int>()).Distinct().ToList();

        var toDelete = existingRelations
            .Where(x => !newTypeIds.Contains(x.RecordTypeId) && !x.IsDeleted)
            .ToList();
        foreach (var item in toDelete)
        {
            _context.EventRecordTypes.Remove(item);
        }

        var toRestore = existingRelations
            .Where(x => newTypeIds.Contains(x.RecordTypeId) && x.IsDeleted)
            .ToList();
        foreach (var item in toRestore)
        {
            item.IsDeleted = false;
            _context.EventRecordTypes.Update(item);
        }

        var toInsertIds = newTypeIds.Except(existingTypeIds).ToList();
        foreach (var typeId in toInsertIds)
        {
            _context.EventRecordTypes.Add(new EventRecordType
            {
                EventId = entity.Id,
                RecordTypeId = typeId
            });
        }

        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Ejecuta el borrado lógico del evento a través del interceptor global de AppDbContext.
    /// </summary>
    public async Task DeleteAsync(Event entity)
    {
        _context.Events.Remove(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Persiste cambios puntuales como restauración lógica sin tocar relaciones de formularios.
    /// </summary>
    public async Task UpdateSimpleAsync(Event entity)
    {
        _context.Events.Update(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Obtiene los formularios activos permitidos para un evento (con sus campos cargados) evaluando cada cargo del líder.
    /// Evalúa (Tipo de estructura + Cargo) sobre la misma membresía para evitar falsos cruces en múltiples sombreros.
    /// </summary>
    public async Task<List<RecordType>> GetAllowedRecordTypesForEventAsync(int eventId, int? memberId, bool isAdminOrSuper)
    {
        var allEventRecordTypes = await _context.EventRecordTypes
            .AsNoTracking()
            .AsSplitQuery()
            .Include(ert => ert.RecordType)
                .ThenInclude(rt => rt!.Fields)
            .Where(ert => ert.EventId == eventId
                && !ert.IsDeleted
                && ert.RecordType != null
                && !ert.RecordType.IsDeleted)
            .Select(ert => ert.RecordType!)
            .ToListAsync();

        if (isAdminOrSuper)
            return allEventRecordTypes;

        if (!memberId.HasValue || allEventRecordTypes.Count == 0)
            return new List<RecordType>();

        var memberships = await _context.OrganizationMembers
            .AsNoTracking()
            .Where(om => om.MemberId == memberId.Value && om.IsActive && !om.IsDeleted)
            .Select(om => new
            {
                om.ChurchFunctionRoleId,
                OrganizationTypeId = om.OrganizationStructure != null ? (int?)om.OrganizationStructure.OrganizationTypeId : null
            })
            .ToListAsync();

        if (memberships.Count == 0)
            return new List<RecordType>();

        return allEventRecordTypes
            .Where(rt => memberships.Any(m =>
                (rt.TargetFunctionRoleId == null || m.ChurchFunctionRoleId == rt.TargetFunctionRoleId.Value) &&
                (rt.TargetOrganizationTypeId == null || m.OrganizationTypeId == rt.TargetOrganizationTypeId.Value)))
            .ToList();
    }

    /// <summary>
    /// Resuelve en bloque los IDs de formularios permitidos por cada evento para un líder sin consultas N+1.
    /// Permite verificar si al líder aún le quedan formularios pendientes hoy antes de ocultar el evento.
    /// </summary>
    public async Task<Dictionary<int, List<int>>> GetAllowedRecordTypeIdsByEventsAsync(List<int> eventIds, int memberId)
    {
        if (eventIds.Count == 0)
            return new Dictionary<int, List<int>>();

        var eventForms = await _context.EventRecordTypes
            .AsNoTracking()
            .Where(ert => eventIds.Contains(ert.EventId)
                && !ert.IsDeleted
                && ert.RecordType != null
                && !ert.RecordType.IsDeleted)
            .Select(ert => new
            {
                ert.EventId,
                ert.RecordTypeId,
                ert.RecordType!.TargetFunctionRoleId,
                ert.RecordType.TargetOrganizationTypeId
            })
            .ToListAsync();

        var memberships = await _context.OrganizationMembers
            .AsNoTracking()
            .Where(om => om.MemberId == memberId && om.IsActive && !om.IsDeleted)
            .Select(om => new
            {
                om.ChurchFunctionRoleId,
                OrganizationTypeId = om.OrganizationStructure != null ? (int?)om.OrganizationStructure.OrganizationTypeId : null
            })
            .ToListAsync();

        return eventForms
            .Where(ef => memberships.Any(m =>
                (ef.TargetFunctionRoleId == null || m.ChurchFunctionRoleId == ef.TargetFunctionRoleId.Value) &&
                (ef.TargetOrganizationTypeId == null || m.OrganizationTypeId == ef.TargetOrganizationTypeId.Value)))
            .GroupBy(ef => ef.EventId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.RecordTypeId).Distinct().ToList());
    }

    /// <summary>
    /// Consulta en una sola query sargable los pares (EventId, RecordTypeId) ya enviados hoy (UTC) por un líder.
    /// Aprovecha el índice ix_registry_events_submission_lookup eliminando el patrón N+1 en GetAllAsync.
    /// </summary>
    public async Task<HashSet<(int EventId, int RecordTypeId)>> GetTodaySubmittedRecordTypePairsAsync(int leaderId, List<int> eventIds)
    {
        if (eventIds.Count == 0)
            return new HashSet<(int, int)>();

        var todayUtc = DateTime.UtcNow.Date;
        var tomorrowUtc = todayUtc.AddDays(1);

        var pairs = await _context.RegistryEvents
            .AsNoTracking()
            .Where(r => r.LeaderId == leaderId
                && !r.IsDeleted
                && eventIds.Contains(r.EventId)
                && r.RegistryDate >= todayUtc
                && r.RegistryDate < tomorrowUtc)
            .Select(r => new { r.EventId, r.RecordTypeId })
            .Distinct()
            .ToListAsync();

        return pairs.Select(p => (p.EventId, p.RecordTypeId)).ToHashSet();
    }
}