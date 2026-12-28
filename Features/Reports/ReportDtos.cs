using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace IglesiaBackend.Features.Reports.Dtos;

/// <summary>
/// DTO de lectura para una plantilla configurada en el Constructor de Reportes.
/// </summary>
public class ReportDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int TypeReport { get; set; }
    public JsonDocument Configuration { get; set; } = JsonDocument.Parse("{}");
    public bool IsDeleted { get; set; }
}

/// <summary>
/// DTO de entrada para crear o actualizar una plantilla de reporte dinámico.
/// </summary>
public class ReportCreateUpdateDto
{
    [Required(ErrorMessage = "El nombre del reporte es obligatorio.")]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(255)]
    public string? Description { get; set; }

    [Required]
    public int TypeReport { get; set; }

    [Required]
    public JsonDocument Configuration { get; set; } = JsonDocument.Parse("{}");
}

/// <summary>
/// Describe una columna seleccionable (fija o dinámica del formulario) para construir reportes.
/// </summary>
public class ReportColumnDto
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool IsDynamic { get; set; }
    public bool IsRequired { get; set; }
    public string DataType { get; set; } = "STRING";
}

/// <summary>
/// Solicitud de ejecución de reporte tabular semanal o serie gráfica con filtros de fecha y estructura.
/// </summary>
public class DynamicReportRequestDto
{
    [Required]
    public int RecordTypeId { get; set; }

    public int? EventId { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public int? StructureId { get; set; }

    [Required]
    public List<string> SelectedColumns { get; set; } = new();
}

/// <summary>
/// Serie semanal para gráficas de tendencias con métricas estrictamente enteras (100% INT/long).
/// </summary>
public class ChartSeriesDto
{
    public string GroupName { get; set; } = string.Empty;
    public Dictionary<string, long> Metrics { get; set; } = new();
}