using IglesiaBackend.Features.Users.Dtos;

namespace IglesiaBackend.Features.Users;

/// <summary>
/// Mapper estático concreto para proyectar entidades User hacia/desde sus DTOs administrativos.
/// Centraliza el filtrado de roles activos y la resolución de auditoría legible sin librerías externas.
/// </summary>
public static class UserMapper
{
    /// <summary>
    /// Convierte una entidad User en UserDto incluyendo miembro vinculado, roles activos y auditoría resuelta.
    /// </summary>
    public static UserDto ToDto(User entity, Dictionary<int, string>? auditUsers = null)
    {
        return new UserDto
        {
            Id = entity.Id,
            Username = entity.Username,
            MemberId = entity.MemberId,
            MemberFullName = entity.Member != null
                ? $"{entity.Member.FirstName} {entity.Member.LastName}"
                : "Desconocido",
            MemberPhotoUrl = entity.Member?.PhotoUrl,
            IsActive = entity.IsActive,
            IsDeleted = entity.IsDeleted,
            MustChangePassword = entity.MustChangePassword,
            CreatedDate = entity.CreateAt,
            CreatedBy = ResolveAuditUser(entity.IdUserCreateAt, auditUsers),
            LastModifiedDate = entity.UpdateAt,
            LastModifiedBy = ResolveAuditUser(entity.IdUserUpdateAt, auditUsers),
            SystemRoles = entity.UserSystemRoles?
                .Where(usr => !usr.IsDeleted && usr.SystemRole != null && !usr.SystemRole.IsDeleted)
                .Select(usr => new UserSystemRoleDto
                {
                    Id = usr.SystemRole!.Id,
                    Name = usr.SystemRole.Name
                })
                .ToList() ?? new List<UserSystemRoleDto>()
        };
    }

    /// <summary>
    /// Crea una nueva entidad User lista para recibir su hash de contraseña y asignaciones de roles en el servicio.
    /// </summary>
    public static User ToEntity(UserCreateUpdateDto dto)
    {
        return new User
        {
            Username = dto.Username.Trim(),
            PasswordHash = string.Empty,
            MemberId = dto.MemberId,
            IsActive = dto.IsActive,
            MustChangePassword = dto.MustChangePassword,
            IsDeleted = false
        };
    }

    /// <summary>
    /// Actualiza los campos editables de una cuenta existente sin tocar el estado de borrado lógico.
    /// </summary>
    public static void UpdateEntity(User entity, UserCreateUpdateDto dto)
    {
        entity.Username = dto.Username.Trim();
        entity.MemberId = dto.MemberId;
        entity.IsActive = dto.IsActive;
        entity.MustChangePassword = dto.MustChangePassword;
    }

    /// <summary>
    /// Resuelve un identificador de usuario de auditoría al nombre completo cargado en memoria.
    /// </summary>
    private static string? ResolveAuditUser(int? userId, Dictionary<int, string>? auditUsers)
    {
        if (!userId.HasValue) return null;
        if (auditUsers != null && auditUsers.TryGetValue(userId.Value, out var displayName))
            return displayName;
        return $"Usuario #{userId.Value}";
    }
}