using IglesiaBackend.Features.Reports.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.Reports;

/// <summary>
/// Controlador del Constructor de Reportes, matrices semanales y gráficas de tendencias.
/// Gobierna el acceso operativo mediante MIN_AUTHORITY_LEVEL_REPORTS y restringe la gestión de plantillas por rol.
/// </summary>
[ApiController]
[Route("api/reports")]
[Authorize]
public class ReportController : ControllerBase
{
    private readonly ReportService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de reportes.
    /// </summary>
    public ReportController(ReportService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista las plantillas de reportes autorizadas para el usuario autenticado.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        try
        {
            return Ok(await _service.GetAllAsync());
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Obtiene una plantilla de reporte por identificador validando el permiso de reportería.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        try
        {
            var result = await _service.GetByIdAsync(id);
            return result == null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Crea una nueva plantilla de reporte dinámico (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Create([FromBody] ReportCreateUpdateDto dto)
    {
        var created = await _service.CreateAsync(dto);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    /// <summary>
    /// Actualiza una plantilla de reporte existente (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Update(int id, [FromBody] ReportCreateUpdateDto dto)
    {
        var updated = await _service.UpdateAsync(id, dto);
        return updated ? NoContent() : NotFound();
    }

    /// <summary>
    /// Da de baja lógica a una plantilla de reporte (exclusivo de SuperAdmin).
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _service.DeleteAsync(id);
        return deleted ? NoContent() : NotFound();
    }

    /// <summary>
    /// Restaura una plantilla de reporte eliminada lógicamente (exclusivo de SuperAdmin).
    /// </summary>
    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Restore(int id)
    {
        var success = await _service.RestoreAsync(id);
        return success ? NoContent() : NotFound();
    }

    /// <summary>
    /// Retorna las columnas fijas y dinámicas activas de un formulario para diseñar o exportar reportes.
    /// </summary>
    [HttpGet("available-columns/{recordTypeId:int}")]
    public async Task<IActionResult> GetAvailableColumns(int recordTypeId)
    {
        try
        {
            var columns = await _service.GetAvailableColumnsAsync(recordTypeId);
            return Ok(columns);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Genera la matriz semanal con subtotales y total general en enteros puros filtrada por la rama del usuario.
    /// </summary>
    [HttpPost("generate-flat")]
    public async Task<IActionResult> GenerateFlatReport([FromBody] DynamicReportRequestDto request)
    {
        if (request.SelectedColumns == null || request.SelectedColumns.Count == 0)
            return BadRequest(new { message = "Debe seleccionar al menos una columna para el reporte." });

        try
        {
            var data = await _service.GenerateFlatReportAsync(request);
            return Ok(data);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Genera las series semanales cronológicas en enteros puros para las gráficas de tendencias.
    /// </summary>
    [HttpPost("generate-chart")]
    public async Task<IActionResult> GenerateChartReport([FromBody] DynamicReportRequestDto request)
    {
        if (request.SelectedColumns == null || request.SelectedColumns.Count == 0)
            return BadRequest(new { message = "Seleccione columnas para graficar." });

        try
        {
            var data = await _service.GenerateChartDataAsync(request);
            return Ok(data);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}