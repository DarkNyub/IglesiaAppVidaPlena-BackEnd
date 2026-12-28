using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.RecordTypeFields;

/// <summary>
/// Controlador para administrar los campos dinámicos que componen cada plantilla de formulario.
/// Protege la creación, edición y baja de campos con roles en servidor y expone errores claros de validación.
/// </summary>
[ApiController]
[Route("api/record-type-fields")]
[Authorize]
public class RecordTypeFieldController : ControllerBase
{
    private readonly RecordTypeFieldService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de campos dinámicos.
    /// </summary>
    public RecordTypeFieldController(RecordTypeFieldService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista los campos activos de un formulario ordenados por FieldOrder.
    /// </summary>
    [HttpGet("by-record-type/{recordTypeId:int}")]
    public async Task<IActionResult> GetByRecordType(int recordTypeId)
    {
        return Ok(await _service.GetByRecordTypeAsync(recordTypeId));
    }

    /// <summary>
    /// Obtiene un campo dinámico específico por su identificador.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// Crea un campo dinámico validando tipo permitido (sin DECIMAL), nombre snake_case y expresión FORMULA.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Create([FromBody] RecordTypeFieldCreateUpdateDto dto)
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
    /// Actualiza un campo dinámico existente validando integridad de tipos y fórmulas del formulario.
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Update(int id, [FromBody] RecordTypeFieldCreateUpdateDto dto)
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
    /// Elimina lógicamente un campo verificando que ninguna fórmula activa del formulario dependa de él.
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            var deleted = await _service.DeleteAsync(id);
            return deleted ? NoContent() : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}