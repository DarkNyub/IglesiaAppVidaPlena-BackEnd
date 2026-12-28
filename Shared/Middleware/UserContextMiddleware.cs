using System.Security.Claims;

namespace IglesiaBackend.Shared.Middleware;

/// <summary>
/// Middleware que extrae la identidad del usuario autenticado desde el JWT y la deposita en HttpContext.Items.
/// Centraliza la lectura de claims por petición para evitar duplicación y errores de sensibilidad en servicios y auditoría.
/// </summary>
public class UserContextMiddleware
{
    private readonly RequestDelegate _next;

    /// <summary>
    /// Inicializa el middleware recibiendo el siguiente delegado del pipeline HTTP.
    /// </summary>
    public UserContextMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    /// <summary>
    /// Resuelve UserId, MemberId y UserRole del token activo antes de continuar hacia los controladores.
    /// Garantiza que AppDbContext y los servicios de negocio compartan una única fuente de identidad por request.
    /// </summary>
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var userIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (int.TryParse(userIdClaim, out var userId))
            {
                context.Items["UserId"] = userId;
            }

            var memberIdClaim = context.User.Claims
                .FirstOrDefault(c => c.Type.Equals("memberId", StringComparison.OrdinalIgnoreCase))?.Value;
            if (int.TryParse(memberIdClaim, out var memberId))
            {
                context.Items["MemberId"] = memberId;
            }

            var roleClaim = context.User.FindFirst(ClaimTypes.Role)?.Value
                ?? context.User.Claims.FirstOrDefault(c => c.Type.Equals("role", StringComparison.OrdinalIgnoreCase))?.Value;
            if (!string.IsNullOrWhiteSpace(roleClaim))
            {
                context.Items["UserRole"] = roleClaim.Trim();
            }
        }

        await _next(context);
    }
}