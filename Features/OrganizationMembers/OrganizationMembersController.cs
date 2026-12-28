using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.OrganizationMembers;

/// <summary>
/// Controlador de asignaciones Miembro ↔ Estructura ↔ Cargo ("Múltiples Sombreros").
/// Valida visibilidad descendente en lecturas y protege asignaciones y bajas con roles y jerarquía en servidor.
/// </summary>
[ApiController]
[Route("api/organization-members")]
[Authorize]
public class OrganizationMembersController : ControllerBase
{
    private readonly OrganizationMemberService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de asignaciones organizacionales.
    /// </summary>
    public OrganizationMembersController(OrganizationMemberService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista las asignaciones permitidas según el rol y la rama descendente del usuario autenticado.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Obtiene una asignación específica verificando que pertenezca a la rama permitida del usuario.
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
    /// Lista los miembros y cargos de una estructura validando que pertenezca a la rama descendente del actor.
    /// </summary>
    [HttpGet("by-structure/{structureId:int}")]
    public async Task<IActionResult> GetByStructure(int structureId)
    {
        try
        {
            var result = await _service.GetByStructureAsync(structureId);
            return Ok(result);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Lista los cargos asignados a un miembro verificando que el usuario autenticado tenga alcance sobre él.
    /// </summary>
    [HttpGet("by-member/{memberId:int}")]
    public async Task<IActionResult> GetByMember(int memberId)
    {
        try
        {
            var result = await _service.GetByMemberAsync(memberId);
            return Ok(result);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Asigna un cargo eclesiástico a un miembro validando duplicados y candado de AuthorityLevel (SuperAdmin y Admin).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Create([FromBody] OrganizationMemberCreateUpdateDto dto)
    {
        try
        {
            var result = await _service.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Actualiza el cargo o vigencia de una asignación verificando candado de AuthorityLevel (SuperAdmin y Admin).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Update(int id, [FromBody] OrganizationMemberCreateUpdateDto dto)
    {
        try
        {
            var success = await _service.UpdateAsync(id, dto);
            return success ? NoContent() : NotFound();
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Da de baja lógica a una asignación organizacional (exclusivo de SuperAdmin).
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var success = await _service.DeleteAsync(id);
        return success ? NoContent() : NotFound();
    }

    /// <summary>
    /// Restaura una asignación previamente eliminada lógicamente evitando duplicados activos (exclusivo de SuperAdmin).
    /// </summary>
    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Restore(int id)
    {
        try
        {
            var success = await _service.RestoreAsync(id);
            return success ? NoContent() : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}