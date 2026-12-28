using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace IglesiaBackend.Features.RegistryEvents.Dtos;

/// <summary>
/// DTO de lectura para un registro de bitácora incluyendo estructura exacta, estado "No hubo reunión" y permiso de edición.
/// </summary>
public class RegistryEventDto
{
    public int Id { get; set; }

    public int EventId { get; set; }
    public string? EventName { get; set; }

    public int RecordTypeId { get; set; }
    public string? RecordTypeName { get; set; }

    public int LeaderId { get; set; }
    public string? LeaderName { get; set; }

    /// <summary>
    /// Estructura exacta desde la cual se reportó (resuelve múltiples sombreros y evita mostrar "General").
    /// </summary>
    public int? OrganizationStructureId { get; set; }
    public string? OrganizationStructureName { get; set; }

    public DateTime RegistryDate { get; set; }

    /// <summary>
    /// Indica si el registro corresponde a una justificación formal de "No hubo reunión".
    /// </summary>
    public bool IsNoMeeting { get; set; }
    public string? NoMeetingReason { get; set; }

    /// <summary>
    /// Respuestas dinámicas del formulario almacenadas en JSONB.
    /// </summary>
    public JsonDocument? DataJson { get; set; }

    /// <summary>
    /// Indica si el usuario autenticado puede editar este registro según autoría y REPORT_EDIT_WINDOW_HOURS.
    /// </summary>
    public bool CanEdit { get; set; }

    public bool IsDeleted { get; set; }
}

/// <summary>
/// DTO de entrada para crear o editar un registro de bitácora (reporte normal o "No hubo reunión").
/// </summary>
public class RegistryEventCreateUpdateDto
{
    [Required]
    public int EventId { get; set; }

    [Required]
    public int RecordTypeId { get; set; }

    /// <summary>
    /// Estructura opcional elegida por el líder cuando maneja múltiples estructuras; si es null, el servidor la resuelve.
    /// </summary>
    public int? OrganizationStructureId { get; set; }

    /// <summary>
    /// Bandera para registrar formalmente que no hubo reunión esa semana.
    /// </summary>
    public bool IsNoMeeting { get; set; } = false;

    /// <summary>
    /// Motivo obligatorio cuando IsNoMeeting es verdadero.
    /// </summary>
    [MaxLength(250)]
    public string? NoMeetingReason { get; set; }

    /// <summary>
    /// Respuestas dinámicas del formulario (opcional cuando IsNoMeeting es true).
    /// </summary>
    public JsonDocument? DataJson { get; set; }
}