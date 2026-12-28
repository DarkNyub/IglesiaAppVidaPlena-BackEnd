using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.Settings;

/// <summary>
/// Controlador de parámetros globales y activos gráficos de Marca Blanca.
/// Expone lista blanca pública para el login y reserva toda escritura global exclusivamente al SuperAdmin.
/// </summary>
[ApiController]
[Route("api/settings")]
public class SettingsController : ControllerBase
{
    private readonly SettingsService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de configuración global.
    /// </summary>
    public SettingsController(SettingsService service)
    {
        _service = service;
    }

    /// <summary>
    /// Retorna únicamente las claves públicas seguras (nombre, logos, inicio de semana y paginación) sin requerir token.
    /// </summary>
    [HttpGet("public")]
    [AllowAnonymous]
    public async Task<IActionResult> GetPublicSettings()
    {
        var settings = await _service.GetPublicSettingsAsync();
        return Ok(settings);
    }

    /// <summary>
    /// Retorna la totalidad de parámetros del sistema para consulta administrativa de SuperAdmin y Admin.
    /// </summary>
    [HttpGet]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> GetAllSettings()
    {
        var settings = await _service.GetAllSettingsAsync();
        return Ok(settings);
    }

    /// <summary>
    /// Actualiza parámetros globales (ej. FIRST_DAY_OF_WEEK, umbrales y ventanas) exclusivamente por SuperAdmin.
    /// </summary>
    [HttpPut]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> UpsertSettings([FromBody] List<SettingDto> items)
    {
        try
        {
            var updated = await _service.UpsertSettingsAsync(items);
            return Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Sube y guarda uno de los tres activos gráficos globales (login y avatares por defecto) solo para SuperAdmin.
    /// </summary>
    [HttpPost("upload-system-image")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> UploadSystemImage([FromBody] UploadImageRequest dto)
    {
        try
        {
            var url = await _service.UploadAndSaveImageAsync(dto.Base64Image, dto.Type);
            return Ok(new { url });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = $"Error al subir la imagen: {ex.Message}" });
        }
    }
}

/// <summary>
/// DTO de solicitud para subir una imagen global del sistema en Base64.
/// </summary>
public class UploadImageRequest
{
    public string Base64Image { get; set; } = string.Empty;
    public string Type { get; set; } = "sys_login_logo";
}