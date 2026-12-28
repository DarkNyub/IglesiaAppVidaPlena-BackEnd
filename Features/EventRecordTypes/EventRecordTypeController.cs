using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.EventRecordTypes;

/// <summary>
/// Controlador que gestiona la asociación entre eventos y plantillas de formularios (RecordTypes).
/// Permite lectura autenticada y restringe la asignación o retiro de formularios a roles administrativos.
/// </summary>
[ApiController]
[Route("api/event-record-types")]
[Authorize]
public class EventRecordTypeController : ControllerBase
{
    private readonly EventRecordTypeService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de asociaciones evento-formulario.
    /// </summary>
    public EventRecordTypeController(EventRecordTypeService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista todas las asociaciones activas entre eventos y plantillas de formularios.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Lista los formularios asociados a un evento específico.
    /// </summary>
    [HttpGet("by-event/{eventId:int}")]
    public async Task<IActionResult> GetByEvent(int eventId)
    {
        return Ok(await _service.GetByEventAsync(eventId));
    }

    /// <summary>
    /// Asocia un formulario a un evento evitando duplicados (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Create([FromBody] EventRecordTypeCreateUpdateDto dto)
    {
        try
        {
            var result = await _service.CreateAsync(dto);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Retira lógicamente la asociación entre un evento y un formulario (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _service.DeleteAsync(id);
        return deleted ? NoContent() : NotFound();
    }
}