using IglesiaBackend.Features.RegistryEvents.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.RegistryEvents;

/// <summary>
/// Controlador de la bitácora de reportes enviados y del tablero semanal de faltantes por reportar.
/// Mantiene retirada la anulación operativa de reportes y aplica aislamiento descendente y ventana de gracia en servidor.
/// </summary>
[ApiController]
[Route("api/registry-events")]
[Authorize]
public class RegistryEventController : ControllerBase
{
    private readonly RegistryEventService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de bitácora de eventos.
    /// </summary>
    public RegistryEventController(RegistryEventService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista los reportes visibles según el rol y la rama descendente del usuario autenticado.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Lista los reportes de un evento específico filtrados por el alcance descendente del usuario.
    /// </summary>
    [HttpGet("by-event/{eventId:int}")]
    public async Task<IActionResult> GetByEvent(int eventId)
    {
        return Ok(await _service.GetByEventAsync(eventId));
    }

    /// <summary>
    /// Retorna el resumen semanal y la lista de líderes/estructuras faltantes por reportar en la rama del usuario.
    /// </summary>
    [HttpGet("missing")]
    public async Task<IActionResult> GetMissingReports(
        [FromQuery] DateTime? referenceDate = null,
        [FromQuery] int? eventId = null,
        [FromQuery] int? structureId = null)
    {
        try
        {
            var summary = await _service.GetMissingReportsAsync(referenceDate, eventId, structureId);
            return Ok(summary);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Obtiene un reporte por identificador validando que pertenezca a la rama del usuario autenticado.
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
    /// Registra un nuevo reporte (o justificación de "No hubo reunión") validando bloqueo diario por formulario.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] RegistryEventCreateUpdateDto dto)
    {
        try
        {
            var created = await _service.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Actualiza un reporte existente validando autoría y ventana de gracia configurada en SystemSettings.
    /// </summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] RegistryEventCreateUpdateDto dto)
    {
        try
        {
            var updated = await _service.UpdateAsync(id, dto);
            return updated ? NoContent() : NotFound();
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}