using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace IglesiaBackend.Features.Members;

/// <summary>
/// DTO de lectura completa de un miembro del directorio con auditoría real, usuario vinculado y cargos ordenados.
/// </summary>
public record MemberDto
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string FullName => $"{FirstName} {LastName}";
    public string? Document { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public DateTime? BirthDate { get; set; }
    public string? PhotoUrl { get; set; }
    public JsonDocument? ExtraData { get; set; }

    // --- AUDITORÍA Y ESTADO ---
    public bool IsDeleted { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; }
    public string? LastModifiedBy { get; set; }
    public DateTime? LastModifiedDate { get; set; }

    // --- USUARIO VINCULADO ---
    public MemberLinkedUserDto? LinkedUser { get; set; }
    public bool HasUserAccount => LinkedUser != null;

    // --- CARGOS ECLESIÁSTICOS (ORDENADOS POR AUTHORITY LEVEL DESC) ---
    public List<MemberRoleDto> Roles { get; set; } = new();
    public List<string> RolesSummary { get; set; } = new();
}

/// <summary>
/// DTO liviano para el buscador en servidor de miembros disponibles al crear una cuenta de usuario.
/// </summary>
public class MemberSearchItemDto
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string FullName => $"{FirstName} {LastName}".Trim();
    public string? Document { get; set; }
    public string? Email { get; set; }
    public string? PhotoUrl { get; set; }
}

/// <summary>
/// Información resumida de la cuenta de acceso vinculada a un miembro.
/// </summary>
public class MemberLinkedUserDto
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

/// <summary>
/// Cargo eclesiástico activo de un miembro dentro de una estructura organizacional con su peso jerárquico.
/// </summary>
public class MemberRoleDto
{
    public int OrganizationStructureId { get; set; }
    public string OrganizationName { get; set; } = string.Empty;
    public int ChurchFunctionRoleId { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public int AuthorityLevel { get; set; }
}

/// <summary>
/// DTO de entrada para crear o actualizar un miembro y sus asignaciones de cargos.
/// </summary>
public class MemberCreateUpdateDto
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [MaxLength(200)]
    public string FirstName { get; set; } = string.Empty;

    [Required(ErrorMessage = "El apellido es obligatorio.")]
    [MaxLength(200)]
    public string LastName { get; set; } = string.Empty;

    [MaxLength(20)]
    public string? Document { get; set; }

    [MaxLength(30)]
    public string? Phone { get; set; }

    [MaxLength(150)]
    public string? Email { get; set; }

    [MaxLength(2000)]
    public string? Address { get; set; }

    public DateTime? BirthDate { get; set; }
    public string? PhotoBase64 { get; set; }
    public JsonDocument? ExtraData { get; set; }
    public List<MemberRoleAssignmentDto> Roles { get; set; } = new();
}

/// <summary>
/// Fila individual de Carga Masiva Unificada que permite crear/actualizar miembro y generar opcionalmente su cuenta User.
/// </summary>
public class MemberBulkItemDto : MemberCreateUpdateDto
{
    /// <summary>
    /// Número de fila original en el archivo Excel para reportar trazabilidad exacta en el .txt de resultados.
    /// </summary>
    public int RowNumber { get; set; }

    /// <summary>
    /// Indica si debe crearse una cuenta de acceso con MustChangePassword = true para este miembro.
    /// </summary>
    public bool CreateUser { get; set; } = false;

    /// <summary>
    /// Nombre de usuario deseado; si se omite con CreateUser = true, el servidor genera uno único automáticamente.
    /// </summary>
    [MaxLength(100)]
    public string? Username { get; set; }

    /// <summary>
    /// ID del rol técnico de sistema (opcional; por defecto se resuelve al rol oficial Lider).
    /// </summary>
    public int? SystemRoleId { get; set; }
}

/// <summary>
/// Par estructura-cargo asignado a un miembro.
/// </summary>
public class MemberRoleAssignmentDto
{
    public int StructureId { get; set; }
    public int RoleId { get; set; }
}

/// <summary>
/// Contenedor de Carga Masiva Unificada con sede destino obligatoria para evitar miembros sueltos.
/// </summary>
public class MemberBulkDto
{
    public int? TargetStructureId { get; set; }
    public List<MemberBulkItemDto> Members { get; set; } = new();
}

/// <summary>
/// Detalle del resultado de una fila procesada en Carga Masiva Unificada para visualización y descarga en .txt.
/// </summary>
public class MemberBulkRowResultDto
{
    public int RowNumber { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Document { get; set; }
    public string Status { get; set; } = string.Empty; // CREATED, UPDATED, UNCHANGED, SKIPPED, ERROR
    public List<string> ChangedFields { get; set; } = new();
    public string? GeneratedUsername { get; set; }
    public string? TemporaryPassword { get; set; }
    public string Detail { get; set; } = string.Empty;
}

/// <summary>
/// Resumen global de Carga Masiva Unificada incluyendo conteos, detalle por fila y texto formateado para archivo .txt.
/// </summary>
public class MemberBulkUploadResultDto
{
    public int Count { get; set; }
    public int CreatedCount { get; set; }
    public int UpdatedCount { get; set; }
    public int UnchangedCount { get; set; }
    public int SkippedCount { get; set; }
    public int UsersCreatedCount { get; set; }
    public int ErrorCount { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<MemberBulkRowResultDto> Items { get; set; } = new();
    public string ReportText { get; set; } = string.Empty;
}

/// <summary>
/// DTO dedicado para actualizar exclusivamente el bloque ui_config personal en ExtraData.
/// Permite que cualquier rol autenticado guarde tema y escala sin permisos de edición de miembros.
/// </summary>
public class MemberUiConfigDto
{
    [Required]
    public JsonElement UiConfig { get; set; }
}