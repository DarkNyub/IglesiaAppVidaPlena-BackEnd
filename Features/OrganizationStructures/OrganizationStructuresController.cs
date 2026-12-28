using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.OrganizationStructures;

/// <summary>
/// Controlador del árbol jerárquico de estructuras organizacionales (iglesias, bloques, redes, ministerios y grupos).
/// Aplica aislamiento descendente en lectura y controla por roles la administración, clonado y bajas.
/// </summary>
[ApiController]
[Route("api/organization-structures")]
[Authorize]
public class OrganizationStructuresController : ControllerBase
{
    private readonly OrganizationStructureService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de estructuras organizacionales.
    /// </summary>
    public OrganizationStructuresController(OrganizationStructureService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista las estructuras visibles según el rol y la rama descendente del usuario autenticado.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Obtiene una estructura por ID validando que pertenezca al alcance permitido del usuario autenticado.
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
    /// Obtiene las sub-estructuras directas de un nodo padre verificando permisos sobre la rama consultada.
    /// </summary>
    [HttpGet("{id:int}/children")]
    public async Task<IActionResult> GetChildren(int id)
    {
        try
        {
            var result = await _service.GetChildrenAsync(id);
            return Ok(result);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Crea un nuevo nodo en el árbol organizacional (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Create([FromBody] OrganizationStructureCreateUpdateDto dto)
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
    /// Actualiza un nodo existente validando integridad jerárquica contra ciclos (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Update(int id, [FromBody] OrganizationStructureCreateUpdateDto dto)
    {
        try
        {
            var success = await _service.UpdateAsync(id, dto);
            return success ? NoContent() : NotFound();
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
    /// Da de baja lógica a una estructura si no posee hijos ni miembros activos (exclusivo de SuperAdmin).
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            var success = await _service.DeleteAsync(id);
            return success ? NoContent() : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Restaura una estructura previamente eliminada lógicamente (exclusivo de SuperAdmin).
    /// </summary>
    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Restore(int id)
    {
        var success = await _service.RestoreAsync(id);
        return success ? NoContent() : NotFound();
    }

    /// <summary>
    /// Clona una estructura hacia una nueva sede o rama evitando heredar redes ni grupos locales al clonar una iglesia.
    /// </summary>
    [HttpPost("{id:int}/clone")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Clone(int id, [FromBody] CloneOrganizationStructureDto dto)
    {
        try
        {
            var success = await _service.CloneDeepAsync(id, dto);
            return success ? NoContent() : NotFound(new { message = "Estructura original no encontrada." });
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