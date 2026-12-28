using IglesiaBackend.Data;
using IglesiaBackend.Features.RecordTypeFields;
using Microsoft.EntityFrameworkCore;

namespace IglesiaBackend.Features.RecordTypes;

/// <summary>
/// Repositorio concreto para plantillas de formularios dinámicos y sincronización inteligente de sus campos.
/// Mantiene trazabilidad histórica aplicando soft delete sobre campos retirados y reciclando nombres existentes.
/// </summary>
public class RecordTypeRepository
{
    private readonly AppDbContext _context;

    /// <summary>
    /// Inicializa el repositorio con el contexto de base de datos PostgreSQL.
    /// </summary>
    public RecordTypeRepository(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Lista todas las plantillas de formularios (incluyendo borradas) con su targeting y campos ordenados.
    /// </summary>
    public async Task<List<RecordType>> GetAllAsync()
    {
        return await _context.RecordTypes
            .AsNoTracking()
            .IgnoreQueryFilters()
            .AsSplitQuery()
            .Include(rt => rt.TargetOrganizationType)
            .Include(rt => rt.TargetFunctionRole)
            .Include(rt => rt.Fields.OrderBy(f => f.FieldOrder))
            .OrderBy(rt => rt.Name)
            .ToListAsync();
    }

    /// <summary>
    /// Obtiene una plantilla por identificador incluyendo registros en soft delete para edición o restauración.
    /// </summary>
    public async Task<RecordType?> GetByIdAsync(int id)
    {
        return await _context.RecordTypes
            .IgnoreQueryFilters()
            .AsSplitQuery()
            .Include(rt => rt.TargetOrganizationType)
            .Include(rt => rt.TargetFunctionRole)
            .Include(rt => rt.Fields.OrderBy(f => f.FieldOrder))
            .FirstOrDefaultAsync(r => r.Id == id);
    }

    /// <summary>
    /// Inserta una nueva plantilla junto con sus campos dinámicos iniciales.
    /// </summary>
    public async Task<RecordType> AddAsync(RecordType entity)
    {
        _context.RecordTypes.Add(entity);
        await _context.SaveChangesAsync();
        return entity;
    }

    /// <summary>
    /// Persiste modificaciones sobre una plantilla existente.
    /// </summary>
    public async Task UpdateAsync(RecordType entity)
    {
        _context.RecordTypes.Update(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Ejecuta el borrado lógico de la plantilla mediante el interceptor global de AppDbContext.
    /// </summary>
    public async Task DeleteAsync(RecordType entity)
    {
        _context.RecordTypes.Remove(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Obtiene la primera plantilla activa vinculada a un evento con sus campos ordenados por FieldOrder.
    /// </summary>
    public async Task<RecordType?> GetByEventIdAsync(int eventId)
    {
        return await _context.RecordTypes
            .AsNoTracking()
            .Include(rt => rt.Fields.OrderBy(f => f.FieldOrder))
            .Where(rt => !rt.IsDeleted && rt.EventRecordTypes.Any(ert => ert.EventId == eventId && !ert.IsDeleted))
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Persiste cambios simples como restauración lógica sin alterar la colección de campos.
    /// </summary>
    public async Task UpdateSimpleAsync(RecordType entity)
    {
        _context.RecordTypes.Update(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Sincroniza campos entrantes (actualiza, resucita o inserta incluyendo fórmulas) y retira con soft delete los omitidos.
    /// </summary>
    public async Task UpdateWithFieldsAsync(RecordType entity, List<RecordTypeFieldCreateUpdateDto> incomingFields)
    {
        _context.RecordTypes.Update(entity);

        var existingFields = await _context.RecordTypeFields
            .IgnoreQueryFilters()
            .Where(f => f.RecordTypeId == entity.Id)
            .ToListAsync();

        foreach (var incoming in incomingFields)
        {
            var match = existingFields.FirstOrDefault(f =>
                f.Name.Equals(incoming.Name, StringComparison.OrdinalIgnoreCase));

            if (match != null)
            {
                match.Name = incoming.Name;
                match.Label = incoming.Label;
                match.DataType = incoming.DataType;
                match.MemberSelectionLogic = incoming.MemberSelectionLogic;
                match.IsFormula = incoming.IsFormula;
                match.FormulaExpression = incoming.FormulaExpression;
                match.IsRequired = incoming.IsRequired;
                match.FieldOrder = incoming.FieldOrder;
                match.IsActive = true;

                if (match.IsDeleted)
                    match.IsDeleted = false;

                _context.RecordTypeFields.Update(match);
            }
            else
            {
                _context.RecordTypeFields.Add(new RecordTypeField
                {
                    RecordTypeId = entity.Id,
                    Name = incoming.Name,
                    Label = incoming.Label,
                    DataType = incoming.DataType,
                    MemberSelectionLogic = incoming.MemberSelectionLogic,
                    IsFormula = incoming.IsFormula,
                    FormulaExpression = incoming.FormulaExpression,
                    IsRequired = incoming.IsRequired,
                    FieldOrder = incoming.FieldOrder,
                    IsActive = true
                });
            }
        }

        var incomingNames = incomingFields
            .Select(i => i.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var fieldsToRetire = existingFields
            .Where(f => !incomingNames.Contains(f.Name) && !f.IsDeleted)
            .ToList();

        foreach (var field in fieldsToRetire)
        {
            field.IsActive = false;
            _context.RecordTypeFields.Remove(field);
        }

        await _context.SaveChangesAsync();
    }
}