using IglesiaBackend.Features.Users.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.Users;

/// <summary>
/// Controlador administrativo para la gestión paginada y segura de cuentas de acceso del sistema.
/// Aplica control de acceso por roles en servidor y reserva borrado y restauración al SuperAdmin.
/// </summary>
[ApiController]
[Route("api/users")]
[Authorize(Roles = "SuperAdmin,Admin")]
public class UserController : ControllerBase
{
    private readonly UserService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de usuarios.
    /// </summary>
    public UserController(UserService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista todas las cuentas de usuario registradas (mantenido por compatibilidad con pantallas previas).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Lista cuentas de usuario paginadas en servidor con filtros por búsqueda, rol, estado y sede/estructura.
    /// </summary>
    [HttpGet("paged")]
    public async Task<IActionResult> GetPaged(
        [FromQuery] string? search = null,
        [FromQuery] int? systemRoleId = null,
        [FromQuery] string? status = null,
        [FromQuery] int? structureId = null,
        [FromQuery] string sortBy = "username",
        [FromQuery] bool ascending = true,
        [FromQuery] int page = 1,
        [FromQuery] int? pageSize = null)
    {
        var result = await _service.GetPagedAsync(
            search,
            systemRoleId,
            status,
            structureId,
            sortBy,
            ascending,
            page,
            pageSize);

        return Ok(result);
    }

    /// <summary>
    /// Obtiene el detalle de un usuario por su identificador.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// Crea una cuenta de acceso vinculada a un miembro activo validando permisos jerárquicos y unicidad.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UserCreateUpdateDto dto)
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
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Actualiza datos, contraseña opcional y roles de un usuario impidiendo a Admin modificar al SuperAdmin.
    /// </summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] UserCreateUpdateDto dto)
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
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Elimina lógicamente una cuenta de usuario; operación reservada exclusivamente al SuperAdmin.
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

    /// <summary>
    /// Suspende o reactiva el inicio de sesión de un usuario validando vigencia del miembro y protección del SuperAdmin.
    /// </summary>
    [HttpPost("{id:int}/toggle-active")]
    public async Task<IActionResult> ToggleActive(int id)
    {
        try
        {
            var success = await _service.ToggleActiveAsync(id);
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
    /// Restaura una cuenta eliminada lógicamente; operación reservada al SuperAdmin con validación de miembro activo.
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