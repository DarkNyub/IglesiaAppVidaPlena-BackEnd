namespace IglesiaBackend.Shared.Dtos;

/// <summary>
/// Contrato estándar de respuesta paginada reutilizable en listados de gran volumen (Usuarios, Miembros, Bitácora).
/// Entrega los elementos de la página actual junto con metadatos de navegación para scroll infinito en Flutter.
/// </summary>
public class PagedResult<T>
{
    public List<T> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }

    /// <summary>
    /// Total de páginas calculado con redondeo entero hacia arriba según TotalCount y PageSize.
    /// </summary>
    public int TotalPages => PageSize > 0
        ? (int)Math.Ceiling((double)TotalCount / PageSize)
        : 0;

    /// <summary>
    /// Indica si existen páginas posteriores disponibles para carga incremental en el cliente móvil.
    /// </summary>
    public bool HasNextPage => Page < TotalPages;

    /// <summary>
    /// Indica si existe una página anterior a la solicitada.
    /// </summary>
    public bool HasPreviousPage => Page > 1;
}