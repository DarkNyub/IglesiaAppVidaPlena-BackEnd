using IglesiaBackend.Features.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.Auth;

/// <summary>
/// Controlador de autenticación y cambio de contraseña propia de la plataforma.
/// Expone únicamente endpoints seguros de sesión y elimina utilidades expuestas de hashing.
/// </summary>
[ApiController]
[Route("api/auth")]
[Consumes("application/json")]
public class AuthController : ControllerBase
{
    private readonly UserService _userService;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de usuarios.
    /// </summary>
    public AuthController(UserService userService)
    {
        _userService = userService;
    }

    /// <summary>
    /// Autentica al usuario verificando credenciales, estado de cuenta y vigencia del miembro asociado.
    /// Retorna 401 ante credenciales inválidas y 403 cuando la cuenta o el miembro están suspendidos.
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Login([FromBody] LoginDto dto)
    {
        try
        {
            var result = await _userService.LoginAsync(dto);
            return Ok(result);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Permite al usuario autenticado actualizar su propia contraseña y despejar la bandera MustChangePassword.
    /// </summary>
    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordDto dto)
    {
        try
        {
            await _userService.ChangeOwnPasswordAsync(dto);
            return NoContent();
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}