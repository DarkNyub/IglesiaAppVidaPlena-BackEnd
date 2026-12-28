using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.ChurchFunctionRoles;

/// <summary>
/// Controlador del catálogo de cargos eclesiásticos y su peso jerárquico (AuthorityLevel).
/// Protege la administración de cargos con roles en servidor evitando escalamiento por usuarios operativos.
/// </summary>
[ApiController]
[Route("api/church-function-roles")]
[Authorize]
public class ChurchFunctionRolesController : ControllerBase
{
    private readonly ChurchFunctionRoleService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de cargos eclesiásticos.
    /// </summary>
    public ChurchFunctionRolesController(ChurchFunctionRoleService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista los cargos eclesiásticos ordenados de mayor a menor AuthorityLevel.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Obtiene el detalle de un cargo eclesiástico por su identificador.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// Crea un nuevo cargo eclesiástico validando su rango de AuthorityLevel (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Create([FromBody] ChurchFunctionRoleCreateUpdateDto dto)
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
    /// Actualiza un cargo eclesiástico existente y su peso jerárquico (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Update(int id, [FromBody] ChurchFunctionRoleCreateUpdateDto dto)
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
    /// Elimina lógicamente un cargo eclesiástico del catálogo (exclusivo de SuperAdmin).
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _service.DeleteAsync(id);
        return deleted ? NoContent() : NotFound();
    }

    /// <summary>
    /// Restaura un cargo eclesiástico previamente dado de baja lógica (exclusivo de SuperAdmin).
    /// </summary>
    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Restore(int id)
    {
        var success = await _service.RestoreAsync(id);
        return success ? NoContent() : NotFound();
    }
}