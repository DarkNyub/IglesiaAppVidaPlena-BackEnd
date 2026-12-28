namespace IglesiaBackend.Features.Members;

/// <summary>
/// Mapper estático concreto para transformar entidades Member hacia/desde DTOs.
/// Centraliza el ordenamiento jerárquico de cargos (AuthorityLevel), la auditoría legible y la normalización de cédula.
/// </summary>
public static class MemberMapper
{
    /// <summary>
    /// Proyecta un Member a MemberDto ordenando sus cargos de mayor a menor AuthorityLevel y resolviendo auditoría.
    /// El primer cargo de la lista resultante representa el cargo principal del miembro en tarjetas y PDFs.
    /// </summary>
    public static MemberDto ToDto(Member entity, Dictionary<int, string>? auditUsers = null)
    {
        var orderedMemberships = entity.OrganizationMemberships?
            .Where(x => x.IsActive && !x.IsDeleted)
            .OrderByDescending(x => x.ChurchFunctionRole?.AuthorityLevel ?? 0)
            .ThenBy(x => x.OrganizationStructure?.Name)
            .ToList() ?? new List<OrganizationMembers.OrganizationMember>();

        return new MemberDto
        {
            Id = entity.Id,
            FirstName = entity.FirstName,
            LastName = entity.LastName,
            Document = entity.Document,
            Phone = entity.Phone,
            Email = entity.Email,
            Address = entity.Address,
            BirthDate = entity.BirthDate,
            PhotoUrl = entity.PhotoUrl,
            ExtraData = entity.ExtraData,
            IsDeleted = entity.IsDeleted,
            CreatedDate = entity.CreateAt,
            CreatedBy = ResolveAuditUser(entity.IdUserCreateAt, auditUsers),
            LastModifiedDate = entity.UpdateAt,
            LastModifiedBy = ResolveAuditUser(entity.IdUserUpdateAt, auditUsers),
            LinkedUser = entity.User != null && !entity.User.IsDeleted
                ? new MemberLinkedUserDto
                {
                    Id = entity.User.Id,
                    Username = entity.User.Username,
                    IsActive = entity.User.IsActive
                }
                : null,
            Roles = orderedMemberships
                .Select(x => new MemberRoleDto
                {
                    OrganizationStructureId = x.OrganizationStructureId,
                    OrganizationName = x.OrganizationStructure?.Name ?? "Desconocido",
                    ChurchFunctionRoleId = x.ChurchFunctionRoleId,
                    RoleName = x.ChurchFunctionRole?.Name ?? "Desconocido",
                    AuthorityLevel = x.ChurchFunctionRole?.AuthorityLevel ?? 0
                })
                .ToList(),
            RolesSummary = orderedMemberships
                .Select(x => $"{x.ChurchFunctionRole?.Name ?? "Rol"} en {x.OrganizationStructure?.Name ?? "Estructura"}")
                .ToList()
        };
    }

    /// <summary>
    /// Construye una nueva entidad Member limpiando espacios y convirtiendo cédulas vacías a null.
    /// </summary>
    public static Member ToEntity(MemberCreateUpdateDto dto)
    {
        return new Member
        {
            FirstName = dto.FirstName.Trim(),
            LastName = dto.LastName.Trim(),
            Document = NormalizeOptionalText(dto.Document),
            Phone = NormalizeOptionalText(dto.Phone),
            Email = NormalizeOptionalText(dto.Email),
            Address = NormalizeOptionalText(dto.Address),
            BirthDate = dto.BirthDate,
            ExtraData = dto.ExtraData
        };
    }

    /// <summary>
    /// Aplica los cambios permitidos del DTO sobre una entidad Member existente manteniendo la normalización de campos.
    /// </summary>
    public static void UpdateEntity(Member entity, MemberCreateUpdateDto dto)
    {
        entity.FirstName = dto.FirstName.Trim();
        entity.LastName = dto.LastName.Trim();
        entity.Document = NormalizeOptionalText(dto.Document);
        entity.Phone = NormalizeOptionalText(dto.Phone);
        entity.Email = NormalizeOptionalText(dto.Email);
        entity.Address = NormalizeOptionalText(dto.Address);
        entity.BirthDate = dto.BirthDate;
        entity.ExtraData = dto.ExtraData;
    }

    /// <summary>
    /// Traduce un identificador numérico de usuario de auditoría al nombre legible si existe en el diccionario cargado.
    /// </summary>
    private static string? ResolveAuditUser(int? userId, Dictionary<int, string>? auditUsers)
    {
        if (!userId.HasValue) return null;
        if (auditUsers != null && auditUsers.TryGetValue(userId.Value, out var displayName))
            return displayName;
        return $"Usuario #{userId.Value}";
    }

    /// <summary>
    /// Recorta espacios de textos opcionales y devuelve null si queda vacío para respetar índices únicos parciales.
    /// </summary>
    private static string? NormalizeOptionalText(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }
}