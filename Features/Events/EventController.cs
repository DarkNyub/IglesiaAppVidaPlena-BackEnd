using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.Events;

/// <summary>
/// Controlador del calendario de eventos y resolución de formularios habilitados según los cargos del líder.
/// Protege la administración por roles en servidor y expone códigos HTTP semánticos ante bloqueos de rama (BOLA).
/// </summary>
[ApiController]
[Route("api/events")]
[Authorize]
public class EventController : ControllerBase
{
    private readonly EventService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de eventos.
    /// </summary>
    public EventController(EventService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista los eventos visibles para el usuario autenticado (filtrando completados hoy para líderes).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Obtiene un evento por identificador validando que pertenezca al alcance del usuario autenticado.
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
    /// Crea un nuevo evento con sus formularios asociados y devuelve su sede recargada (SuperAdmin y Admin).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Create([FromBody] EventCreateUpdateDto dto)
    {
        try
        {
            var result = await _service.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Actualiza un evento existente y sincroniza sus plantillas de formularios (SuperAdmin y Admin).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Update(int id, [FromBody] EventCreateUpdateDto dto)
    {
        try
        {
            var updated = await _service.UpdateAsync(id, dto);
            return updated ? NoContent() : NotFound();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Da de baja lógica a un evento del calendario (exclusivo de SuperAdmin).
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _service.DeleteAsync(id);
        return deleted ? NoContent() : NotFound();
    }

    /// <summary>
    /// Restaura un evento previamente eliminado lógicamente (exclusivo de SuperAdmin).
    /// </summary>
    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Restore(int id)
    {
        var success = await _service.RestoreAsync(id);
        return success ? NoContent() : NotFound();
    }

    /// <summary>
    /// Retorna la lista de formularios permitidos y pendientes para este evento según los cargos del usuario autenticado.
    /// </summary>
    [HttpGet("{id:int}/structure")]
    public async Task<IActionResult> GetEventStructure(int id)
    {
        try
        {
            var structures = await _service.GetEventFormStructuresAsync(id);
            if (structures == null)
                return NotFound(new { message = "No tienes formularios pendientes asignados para este evento según tus cargos actuales." });

            return Ok(structures);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }
}