using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.ModuleHelps;

/// <summary>
/// Controlador del módulo de ayuda visual contextual (botón "?" en Flutter) parametrizado desde PostgreSQL.
/// Permite lectura autenticada a todos los usuarios y protege la edición/baja con roles en servidor.
/// </summary>
[ApiController]
[Route("api/module-helps")]
[Authorize]
public class ModuleHelpController : ControllerBase
{
    private readonly ModuleHelpService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de guías de ayuda por módulo.
    /// </summary>
    public ModuleHelpController(ModuleHelpService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista todas las guías de ayuda visibles según el rol autenticado.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Consulta la guía activa de una pantalla por su clave técnica (ej. GET /api/module-helps/by-key/members_list).
    /// </summary>
    [HttpGet("by-key/{moduleKey}")]
    public async Task<IActionResult> GetByKey(string moduleKey)
    {
        try
        {
            var result = await _service.GetByKeyAsync(moduleKey);
            return result == null
                ? NotFound(new { message = "Aún no existe una guía configurada para este módulo." })
                : Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Obtiene una guía de ayuda por su identificador numérico.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// Crea una nueva guía de ayuda visual (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Create([FromBody] ModuleHelpCreateUpdateDto dto)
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
    /// Actualiza los pasos, FAQ o video de una guía existente (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Update(int id, [FromBody] ModuleHelpCreateUpdateDto dto)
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
    /// Da de baja lógica a una guía de ayuda visual (exclusivo de SuperAdmin).
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _service.DeleteAsync(id);
        return deleted ? NoContent() : NotFound();
    }

    /// <summary>
    /// Restaura una guía previamente eliminada lógicamente evitando duplicados activos (exclusivo de SuperAdmin).
    /// </summary>
    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Restore(int id)
    {
        try
        {
            var restored = await _service.RestoreAsync(id);
            return restored ? NoContent() : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}