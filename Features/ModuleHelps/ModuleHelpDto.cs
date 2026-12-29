using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace IglesiaBackend.Features.ModuleHelps;

/// <summary>
/// DTO de lectura de una guía de ayuda contextual asociada a una pantalla o módulo de Flutter.
/// </summary>
public class ModuleHelpDto
{
    public int Id { get; set; }
    public string ModuleKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public JsonDocument StepsJson { get; set; } = JsonDocument.Parse("[]");
    public JsonDocument? FaqJson { get; set; }
    public string? VideoUrl { get; set; }
    public bool IsDeleted { get; set; }
}

/// <summary>
/// DTO de entrada para crear o actualizar una guía de ayuda visual desde la app móvil.
/// </summary>
public class ModuleHelpCreateUpdateDto
{
    [Required(ErrorMessage = "La clave técnica del módulo (ModuleKey) es obligatoria.")]
    [MaxLength(80)]
    public string ModuleKey { get; set; } = string.Empty;

    [Required(ErrorMessage = "El título de la guía es obligatorio.")]
    [MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Arreglo JSON con los pasos cortos de uso (ej. ["Paso 1...", "Paso 2..."]).
    /// </summary>
    [Required]
    public JsonDocument StepsJson { get; set; } = JsonDocument.Parse("[]");

    /// <summary>
    /// Arreglo JSON opcional con preguntas frecuentes ([{ "question": "...", "answer": "..." }]).
    /// </summary>
    public JsonDocument? FaqJson { get; set; }

    /// <summary>
    /// URL segura opcional (http/https) hacia un video tutorial corto del módulo.
    /// </summary>
    [MaxLength(500)]
    public string? VideoUrl { get; set; }
}