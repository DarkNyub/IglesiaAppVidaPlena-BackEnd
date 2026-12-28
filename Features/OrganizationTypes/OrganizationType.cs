using IglesiaBackend.Shared.Entities;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace IglesiaBackend.Features.OrganizationTypes;

/// <summary>
/// Catálogo que clasifica los niveles del árbol organizacional (Iglesias, Redes, Bloques Ministeriales, Ministerios, Grupos).
/// Permite gobernar targeting de formularios y detección de sedes sin hardcodear nombres en el código.
/// </summary>
public class OrganizationType : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>
    /// Nombre visible del tipo de unidad organizacional.
    /// </summary>
    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Clave técnica interna en mayúsculas sin espacios (ej. CHURCH, NETWORK, MINISTRY_BLOCK, MINISTRY, LIFE_GROUP).
    /// </summary>
    [Required]
    [MaxLength(50)]
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// Descripción opcional del alcance de este tipo dentro de la iglesia.
    /// </summary>
    [MaxLength(500)]
    public string? Description { get; set; }

    /// <summary>
    /// Marca si este tipo representa una Iglesia o Sede para asignar sede por defecto en altas y cargas masivas.
    /// </summary>
    public bool IsChurchRoot { get; set; } = false;
}