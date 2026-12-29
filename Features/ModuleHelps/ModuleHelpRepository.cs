using IglesiaBackend.Data;
using Microsoft.EntityFrameworkCore;

namespace IglesiaBackend.Features.ModuleHelps;

/// <summary>
/// Repositorio concreto para gestionar las guías de ayuda visual por módulo en PostgreSQL.
/// Separa lecturas operativas activas por clave técnica de listados administrativos con soft delete.
/// </summary>
public class ModuleHelpRepository
{
    private readonly AppDbContext _context;

    /// <summary>
    /// Inicializa el repositorio con el contexto de base de datos PostgreSQL.
    /// </summary>
    public ModuleHelpRepository(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Lista las guías ordenadas alfabéticamente por ModuleKey, incluyendo eliminadas si includeDeleted es true.
    /// </summary>
    public async Task<List<ModuleHelp>> GetAllAsync(bool includeDeleted)
    {
        var query = _context.ModuleHelps
            .AsNoTracking()
            .IgnoreQueryFilters()
            .AsQueryable();

        if (!includeDeleted)
            query = query.Where(h => !h.IsDeleted);

        return await query
            .OrderBy(h => h.ModuleKey)
            .ToListAsync();
    }

    /// <summary>
    /// Obtiene una guía por identificador incluyendo registros en soft delete para edición o restauración.
    /// </summary>
    public async Task<ModuleHelp?> GetByIdAsync(int id)
    {
        return await _context.ModuleHelps
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(h => h.Id == id);
    }

    /// <summary>
    /// Obtiene la guía activa asociada a una clave técnica de módulo (insensible a mayúsculas).
    /// </summary>
    public async Task<ModuleHelp?> GetActiveByKeyAsync(string normalizedKey)
    {
        var key = normalizedKey.Trim().ToLower();
        return await _context.ModuleHelps
            .AsNoTracking()
            .FirstOrDefaultAsync(h => !h.IsDeleted && h.ModuleKey.ToLower() == key);
    }

    /// <summary>
    /// Verifica si ya existe otra guía activa registrada con la misma clave técnica ModuleKey.
    /// </summary>
    public async Task<bool> ExistsActiveKeyAsync(string normalizedKey, int? excludeId = null)
    {
        var key = normalizedKey.Trim().ToLower();
        return await _context.ModuleHelps
            .AsNoTracking()
            .AnyAsync(h => !h.IsDeleted
                && h.ModuleKey.ToLower() == key
                && (!excludeId.HasValue || h.Id != excludeId.Value));
    }

    /// <summary>
    /// Inserta una nueva guía de ayuda en PostgreSQL.
    /// </summary>
    public async Task AddAsync(ModuleHelp entity)
    {
        _context.ModuleHelps.Add(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Persiste modificaciones sobre una guía existente.
    /// </summary>
    public async Task UpdateAsync(ModuleHelp entity)
    {
        _context.ModuleHelps.Update(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Ejecuta el borrado lógico de la guía a través del interceptor de auditoría de AppDbContext.
    /// </summary>
    public async Task DeleteAsync(ModuleHelp entity)
    {
        _context.ModuleHelps.Remove(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Persiste cambios simples como la restauración lógica de una guía previamente eliminada.
    /// </summary>
    public async Task UpdateSimpleAsync(ModuleHelp entity)
    {
        _context.ModuleHelps.Update(entity);
        await _context.SaveChangesAsync();
    }
}