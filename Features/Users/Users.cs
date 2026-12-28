using IglesiaBackend.Features.Members;
using IglesiaBackend.Features.UserSystemRoles;
using IglesiaBackend.Shared.Entities;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace IglesiaBackend.Features.Users;

/// <summary>
/// Representa una cuenta de acceso al sistema vinculada 1-a-1 a un miembro activo de la iglesia.
/// Gestiona credenciales, estado de acceso, cambio obligatorio de clave y roles técnicos del sistema.
/// </summary>
public class User : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>
    /// Nombre de usuario único utilizado para iniciar sesión en la plataforma.
    /// </summary>
    [Required, MaxLength(100)]
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Hash seguro de la contraseña generado con PasswordHasher; nunca se almacena en texto plano.
    /// </summary>
    [Required]
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>
    /// Identificador del miembro asociado; exige un perfil activo en el directorio.
    /// </summary>
    [Required]
    public int MemberId { get; set; }

    [ForeignKey(nameof(MemberId))]
    [InverseProperty("User")]
    public Member? Member { get; set; }

    /// <summary>
    /// Controla si la cuenta puede iniciar sesión sin necesidad de eliminarla lógicamente.
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Obliga al usuario a cambiar su contraseña al próximo inicio de sesión (ej. alta por carga masiva).
    /// </summary>
    public bool MustChangePassword { get; set; } = false;

    /// <summary>
    /// Colección de roles técnicos asignados al usuario en la plataforma.
    /// </summary>
    public ICollection<UserSystemRole> UserSystemRoles { get; set; } = new List<UserSystemRole>();
}