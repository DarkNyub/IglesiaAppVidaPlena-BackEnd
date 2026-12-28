using IglesiaBackend.Features.Events;
using IglesiaBackend.Features.Members;
using IglesiaBackend.Features.OrganizationStructures;
using IglesiaBackend.Features.RecordTypes;
using IglesiaBackend.Shared.Entities;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace IglesiaBackend.Features.RegistryEvents;

/// <summary>
/// Representa un reporte enviado en bitácora (o justificación de no reunión) para un evento y formulario.
/// Almacena las respuestas dinámicas en JSONB y vincula la estructura exacta reportada por el líder.
/// </summary>
public class RegistryEvent : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>
    /// Referencia al evento reportado.
    /// </summary>
    [Required]
    public int EventId { get; set; }

    [ForeignKey(nameof(EventId))]
    public Event? Event { get; set; }

    /// <summary>
    /// Referencia a la plantilla de formulario diligenciada.
    /// </summary>
    [Required]
    public int RecordTypeId { get; set; }

    [ForeignKey(nameof(RecordTypeId))]
    public RecordType? RecordType { get; set; }

    /// <summary>
    /// Miembro (líder) que registró el reporte; se extrae siempre del JWT autenticado.
    /// </summary>
    [Required]
    public int LeaderId { get; set; }

    [ForeignKey(nameof(LeaderId))]
    public Member? Leader { get; set; }

    /// <summary>
    /// Estructura exacta desde la que reporta el líder cuando ejerce múltiples cargos (múltiples sombreros).
    /// </summary>
    public int? OrganizationStructureId { get; set; }

    [ForeignKey(nameof(OrganizationStructureId))]
    public OrganizationStructure? OrganizationStructure { get; set; }

    /// <summary>
    /// Fecha y hora UTC del registro en bitácora.
    /// </summary>
    public DateTime RegistryDate { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Indica que el líder reportó formalmente que no hubo reunión en esa fecha para evitar falsos faltantes.
    /// </summary>
    public bool IsNoMeeting { get; set; } = false;

    /// <summary>
    /// Motivo registrado por el líder cuando IsNoMeeting es verdadero.
    /// </summary>
    [MaxLength(250)]
    public string? NoMeetingReason { get; set; }

    /// <summary>
    /// Respuestas dinámicas del formulario mapeadas como jsonb en PostgreSQL (vacío "{}" si no hubo reunión).
    /// </summary>
    [Required]
    public JsonDocument DataJson { get; set; } = JsonDocument.Parse("{}");
}