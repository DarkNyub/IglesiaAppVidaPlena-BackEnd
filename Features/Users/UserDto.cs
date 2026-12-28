using System.ComponentModel.DataAnnotations;

namespace IglesiaBackend.Features.Users.Dtos;

/// <summary>
/// DTO de lectura administrativa de una cuenta de usuario con miembro asociado, roles y auditoría real.
/// </summary>
public class UserDto
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;

    public int MemberId { get; set; }
    public string MemberFullName { get; set; } = string.Empty;
    public string? MemberPhotoUrl { get; set; }

    // --- ESTADO Y SEGURIDAD ---
    public bool IsActive { get; set; }
    public bool IsDeleted { get; set; }
    public bool MustChangePassword { get; set; }

    // --- AUDITORÍA REAL (HEREDADA DE AUDITABLE ENTITY) ---
    public string? CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; }
    public string? LastModifiedBy { get; set; }
    public DateTime? LastModifiedDate { get; set; }

    // --- ROLES DE SISTEMA ---
    public List<UserSystemRoleDto> SystemRoles { get; set; } = new();

    /// <summary>
    /// Resumen textual de los roles técnicos activos del usuario para visualización rápida en tarjetas.
    /// </summary>
    public string RolesSummary => string.Join(", ", SystemRoles.Select(x => x.Name));
}

/// <summary>
/// Rol técnico asignado a un usuario.
/// </summary>
public class UserSystemRoleDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

/// <summary>
/// DTO de entrada para crear o actualizar una cuenta de acceso y sus roles de sistema.
/// </summary>
public class UserCreateUpdateDto
{
    [Required(ErrorMessage = "El nombre de usuario es obligatorio.")]
    [MaxLength(100)]
    public string Username { get; set; } = string.Empty;

    public string? Password { get; set; }

    [Required]
    public int MemberId { get; set; }

    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; } = false;

    public List<int> SystemRoleIds { get; set; } = new();
}