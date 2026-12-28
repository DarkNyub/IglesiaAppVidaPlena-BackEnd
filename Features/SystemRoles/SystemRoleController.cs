using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.SystemRoles;

/// <summary>
/// Controlador de solo lectura para consultar los roles técnicos oficiales del sistema (SuperAdmin, Admin y Lider).
/// Impide creación, edición o borrado desde la UI para proteger las reglas de autorización del backend.
/// </summary>
[ApiController]
[Route("api/system-roles")]
[Authorize(Roles = "SuperAdmin,Admin")]
public class SystemRoleController : ControllerBase
{
    private readonly SystemRoleService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de roles del sistema.
    /// </summary>
    public SystemRoleController(SystemRoleService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista únicamente los roles oficiales activos del sistema disponibles para consulta o asignación.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        return Ok(await _service.GetAllAsync());
    }

    /// <summary>
    /// Obtiene el detalle de un rol técnico activo por su identificador.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return result == null ? NotFound() : Ok(result);
    }
}