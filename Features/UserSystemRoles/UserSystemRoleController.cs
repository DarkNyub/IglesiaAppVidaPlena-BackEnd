using IglesiaBackend.Features.UserSystemRoles.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.UserSystemRoles;

/// <summary>
/// Controlador exclusivo del SuperAdmin para auditar y gestionar asignaciones directas entre usuarios y roles técnicos.
/// Bloquea cualquier escalamiento de privilegios (OWASP A01) por parte de roles Admin o Lider.
/// </summary>
[ApiController]
[Route("api/user-system-roles")]
[Authorize(Roles = "SuperAdmin")]
public class UserSystemRoleController : ControllerBase
{
    private readonly UserSystemRoleService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de asignaciones de roles de sistema.
    /// </summary>
    public UserSystemRoleController(UserSystemRoleService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista todas las asignaciones de roles técnicos registradas en la instancia.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Consulta una asignación específica de rol técnico por su identificador.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// Crea una asignación usuario-rol validando la unicidad del SuperAdmin activo y evitando duplicados.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UserSystemRolCreateUpdateDto dto)
    {
        try
        {
            var result = await _service.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Actualiza una asignación usuario-rol protegiendo al único SuperAdmin activo de duplicación o pérdida de acceso.
    /// </summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] UserSystemRolCreateUpdateDto dto)
    {
        try
        {
            var success = await _service.UpdateAsync(id, dto);
            return success ? NoContent() : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Elimina lógicamente una asignación usuario-rol impidiendo dejar la instancia sin SuperAdmin activo.
    /// </summary>
    [HttpDelete("{id:int}")]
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
    /// Restaura una asignación eliminada lógicamente siempre que no viole la unicidad del SuperAdmin activo.
    /// </summary>
    [HttpPost("{id:int}/restore")]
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