using IglesiaBackend.Features.RecordTypes.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.RecordTypes;

/// <summary>
/// Controlador del diseñador de plantillas de formularios dinámicos y su targeting organizacional.
/// Habilita lectura autenticada para el llenado operativo y protege la administración con roles en servidor.
/// </summary>
[ApiController]
[Route("api/record-types")]
[Authorize]
public class RecordTypeController : ControllerBase
{
    private readonly RecordTypeService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de plantillas de formularios.
    /// </summary>
    public RecordTypeController(RecordTypeService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista las plantillas de formularios con sus campos dinámicos ordenados.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Obtiene una plantilla de formulario por identificador incluyendo su targeting y campos.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// Crea una nueva plantilla de formulario y valida sus campos enteros/fórmulas (SuperAdmin y Admin).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Create([FromBody] RecordTypeCreateUpdateDto dto)
    {
        try
        {
            var created = await _service.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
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
    /// Actualiza una plantilla existente y sincroniza sus campos dinámicos (SuperAdmin y Admin).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Update(int id, [FromBody] RecordTypeCreateUpdateDto dto)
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
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Da de baja lógica a una plantilla de formulario (exclusivo de SuperAdmin).
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _service.DeleteAsync(id);
        return deleted ? NoContent() : NotFound();
    }

    /// <summary>
    /// Retorna la estructura del formulario principal asociado a un evento.
    /// </summary>
    [HttpGet("event/{eventId:int}/structure")]
    public async Task<IActionResult> GetStructure(int eventId)
    {
        var structure = await _service.GetFormStructureForEventAsync(eventId);
        if (structure == null)
            return NotFound(new { message = "Este evento no tiene un formulario configurado." });

        return Ok(structure);
    }

    /// <summary>
    /// Restaura una plantilla de formulario previamente eliminada lógicamente (exclusivo de SuperAdmin).
    /// </summary>
    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Restore(int id)
    {
        var success = await _service.RestoreAsync(id);
        return success ? NoContent() : NotFound();
    }
}