using System.Security.Claims;

namespace IglesiaBackend.Shared.Extensions;

/// <summary>
/// Métodos de extensión sobre HttpContext para consultar la identidad y permisos del usuario autenticado.
/// Reemplaza las lecturas repetidas de Claims en controladores, servicios y AppDbContext.
/// </summary>
public static class HttpContextExtensions
{
    /// <summary>
    /// Obtiene el ID del usuario autenticado para auditoría automática y validaciones de seguridad.
    /// Lee primero desde HttpContext.Items y usa el claim NameIdentifier como respaldo en pruebas unitarias.
    /// </summary>
    public static int? GetUserId(this HttpContext context)
    {
        if (context.Items.TryGetValue("UserId", out var value) && value is int userId)
            return userId;

        var claim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return int.TryParse(claim, out var parsed) ? parsed : null;
    }

    /// <summary>
    /// Obtiene el ID del miembro vinculado al usuario autenticado para aplicar visibilidad descendente (RLS).
    /// Resuelve el claim sin sensibilidad a mayúsculas para homologar todos los módulos.
    /// </summary>
    public static int? GetMemberId(this HttpContext context)
    {
        if (context.Items.TryGetValue("MemberId", out var value) && value is int memberId)
            return memberId;

        var claim = context.User.Claims
            .FirstOrDefault(c => c.Type.Equals("memberId", StringComparison.OrdinalIgnoreCase))?.Value;
        return int.TryParse(claim, out var parsed) ? parsed : null;
    }

    /// <summary>
    /// Obtiene el nombre del rol de sistema activo del usuario autenticado.
    /// Se usa en servicios de negocio para decidir alcance jerárquico y restricciones por rol.
    /// </summary>
    public static string GetUserRole(this HttpContext context)
    {
        if (context.Items.TryGetValue("UserRole", out var value) && value is string role)
            return role;

        return context.User.FindFirst(ClaimTypes.Role)?.Value?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// Indica si el usuario autenticado posee exactamente el rol SuperAdmin.
    /// Evita falsos positivos por coincidencia parcial de texto en controles críticos.
    /// </summary>
    public static bool IsSuperAdmin(this HttpContext context)
    {
        return context.GetUserRole().Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Indica si el usuario autenticado posee rol SuperAdmin o Admin con acceso global de gestión.
    /// Permite omitir el recorte de rama descendente únicamente para administradores autorizados.
    /// </summary>
    public static bool IsAdminOrSuperAdmin(this HttpContext context)
    {
        var role = context.GetUserRole();
        return role.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase)
            || role.Equals("Admin", StringComparison.OrdinalIgnoreCase);
    }
}