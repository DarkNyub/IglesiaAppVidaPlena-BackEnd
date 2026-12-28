using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace IglesiaBackend.Features.Auth;

/// <summary>
/// DTO de solicitud para autenticar a un usuario mediante nombre de usuario y contraseña.
/// </summary>
public class LoginDto
{
    /// <summary>
    /// Nombre de usuario registrado en la tabla users.
    /// </summary>
    [Required(ErrorMessage = "El usuario es obligatorio.")]
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Contraseña en texto plano enviada sobre HTTPS para verificar contra PasswordHash.
    /// </summary>
    [Required(ErrorMessage = "La contraseña es requerida.")]
    public string Password { get; set; } = string.Empty;
}

/// <summary>
/// DTO de solicitud para que el usuario autenticado cambie su propia contraseña.
/// </summary>
public class ChangePasswordDto
{
    /// <summary>
    /// Contraseña actual del usuario para validar identidad antes del cambio.
    /// </summary>
    [Required(ErrorMessage = "La contraseña actual es obligatoria.")]
    public string CurrentPassword { get; set; } = string.Empty;

    /// <summary>
    /// Nueva contraseña que reemplazará a la actual y desactivará MustChangePassword.
    /// </summary>
    [Required(ErrorMessage = "La nueva contraseña es obligatoria.")]
    [MinLength(8, ErrorMessage = "La nueva contraseña debe tener al menos 8 caracteres.")]
    public string NewPassword { get; set; } = string.Empty;
}

/// <summary>
/// DTO de respuesta tras una autenticación exitosa con JWT, perfil visual y nivel jerárquico del usuario.
/// Evita consultas extra al iniciar sesión y permite evaluar permisos de reportes sin hardcode en Flutter.
/// </summary>
public class LoginResultDto
{
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }

    public int UserId { get; set; }
    public int MemberId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string SystemRole { get; set; } = string.Empty;

    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }

    /// <summary>
    /// Indica si Flutter debe redirigir obligatoriamente al flujo de cambio de contraseña.
    /// </summary>
    public bool MustChangePassword { get; set; }

    /// <summary>
    /// Preferencias personales (ui_config) y atributos del miembro cargados desde JSONB.
    /// </summary>
    public JsonDocument? ExtraData { get; set; }

    /// <summary>
    /// Mayor AuthorityLevel entre los cargos eclesiásticos activos del miembro (0 si no tiene cargos).
    /// </summary>
    public int MaxAuthorityLevel { get; set; }

    /// <summary>
    /// Umbral mínimo vigente en SystemSettings (MIN_AUTHORITY_LEVEL_REPORTS) para consultar reportes.
    /// </summary>
    public int MinAuthorityLevelReports { get; set; }

    /// <summary>
    /// Resultado evaluado en servidor que habilita el acceso a Tendencias y Reportes para esta sesión.
    /// </summary>
    public bool CanAccessReports { get; set; }
}