using IglesiaBackend.Shared.Entities;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace IglesiaBackend.Features.ModuleHelps;

/// <summary>
/// Almacena la guía rápida, preguntas frecuentes y video tutorial corto asociado a un módulo o formulario.
/// Alimenta el botón de ayuda "?" en Flutter desde PostgreSQL cumpliendo la política de Cero Hardcode.
/// </summary>
public class ModuleHelp : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>
    /// Clave técnica única que identifica la pantalla o formulario en Flutter (ej. "members_list", "registry_form").
    /// </summary>
    [Required]
    [MaxLength(80)]
    public string ModuleKey { get; set; } = string.Empty;

    /// <summary>
    /// Título visible mostrado en la cabecera del modal de ayuda.
    /// </summary>
    [Required]
    [MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Lista ordenada de pasos rápidos almacenada como arreglo JSON en PostgreSQL (jsonb).
    /// </summary>
    [Required]
    public JsonDocument StepsJson { get; set; } = JsonDocument.Parse("[]");

    /// <summary>
    /// Preguntas frecuentes opcionales en formato JSONB ([{ "question": "...", "answer": "..." }]).
    /// </summary>
    public JsonDocument? FaqJson { get; set; }

    /// <summary>
    /// Enlace opcional a un video tutorial corto para el módulo.
    /// </summary>
    [MaxLength(500)]
    public string? VideoUrl { get; set; }
}