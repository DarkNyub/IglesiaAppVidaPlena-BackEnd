using System.ComponentModel.DataAnnotations;

namespace IglesiaBackend.Features.OrganizationTypes;

/// <summary>
/// DTO de lectura para el catálogo de tipos de organización (Iglesias, Redes, Bloques Ministeriales, Ministerios, Grupos).
/// </summary>
public record OrganizationTypeDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsChurchRoot { get; set; }
    public bool IsDeleted { get; set; }
}

/// <summary>
/// DTO de entrada para crear o actualizar un tipo organizacional y su marca de sede raíz.
/// </summary>
public class OrganizationTypeCreateUpdateDto
{
    [Required(ErrorMessage = "El nombre del tipo de organización es obligatorio.")]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "La clave técnica es obligatoria.")]
    [MaxLength(50)]
    public string Key { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    /// <summary>
    /// Indica si este tipo representa una Iglesia o Sede para la regla de cero miembros sueltos.
    /// </summary>
    public bool IsChurchRoot { get; set; } = false;
}