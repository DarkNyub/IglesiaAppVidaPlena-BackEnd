using IglesiaBackend.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;

namespace IglesiaBackend.Features.Media;

/// <summary>
/// Controlador proxy para servir activos visuales públicos del login y fotos privadas autenticadas desde Cloudflare R2.
/// También habilita la subida autenticada de fotos de evidencia para campos IMAGE_GALLERY en formularios dinámicos.
/// </summary>
[ApiController]
[Route("api/media")]
public class MediaController : ControllerBase
{
    private readonly CloudflareR2StorageService _storage;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de almacenamiento en Cloudflare R2.
    /// </summary>
    public MediaController(CloudflareR2StorageService storage)
    {
        _storage = storage;
    }

    /// <summary>
    /// Sirve únicamente los activos públicos de marca blanca (prefijo system/) con caché HTTP para el login.
    /// </summary>
    [HttpGet("public/{*key}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetPublicMedia(string key)
    {
        try
        {
            var normalizedKey = CloudflareR2StorageService.ValidateObjectKey(key);
            if (!normalizedKey.StartsWith("system/", StringComparison.OrdinalIgnoreCase))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "Este recurso requiere autenticación." });

            var result = await _storage.GetObjectAsync(normalizedKey);
            if (result == null) return NotFound();

            Response.Headers.CacheControl = "public, max-age=86400";
            return File(result.Value.Bytes, result.Value.ContentType);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Sirve fotos privadas de miembros, estructuras y evidencias exigiendo JWT válido en la cabecera Authorization.
    /// </summary>
    [HttpGet("private/{*key}")]
    [Authorize]
    public async Task<IActionResult> GetPrivateMedia(string key)
    {
        try
        {
            var normalizedKey = CloudflareR2StorageService.ValidateObjectKey(key);
            var result = await _storage.GetObjectAsync(normalizedKey);
            if (result == null) return NotFound();

            Response.Headers.CacheControl = "private, max-age=3600";
            return File(result.Value.Bytes, result.Value.ContentType);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Sube una foto de evidencia al prefijo privado evidences/ en R2 para campos IMAGE_GALLERY de formularios.
    /// </summary>
    [HttpPost("upload-evidence")]
    [Authorize]
    public async Task<IActionResult> UploadEvidence([FromBody] UploadEvidenceRequest dto)
    {
        try
        {
            var url = await _storage.UploadImageAsync(dto.Base64Image, "evidences", dto.FileName ?? "evidence.jpg");
            return Ok(new { url });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}

/// <summary>
/// DTO de entrada para subir una imagen de evidencia desde formularios dinámicos en Flutter.
/// </summary>
public class UploadEvidenceRequest
{
    [Required(ErrorMessage = "La imagen en Base64 es obligatoria.")]
    public string Base64Image { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? FileName { get; set; }
}