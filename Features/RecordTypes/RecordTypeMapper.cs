using IglesiaBackend.Features.RecordTypeFields;
using IglesiaBackend.Features.RecordTypes.Dtos;

namespace IglesiaBackend.Features.RecordTypes;

/// <summary>
/// Mapper estático concreto para plantillas de formularios dinámicos (RecordType) y su colección de campos.
/// Reutiliza RecordTypeFieldMapper, filtra campos retirados y conserva configuración de fórmulas enteras.
/// </summary>
public static class RecordTypeMapper
{
    /// <summary>
    /// Proyecta un RecordType a su DTO de lectura con targeting legible y campos activos ordenados por FieldOrder.
    /// </summary>
    public static RecordTypeDto ToDto(RecordType entity)
    {
        return new RecordTypeDto
        {
            Id = entity.Id,
            Name = entity.Name,
            Description = entity.Description,
            IsDeleted = entity.IsDeleted,
            TargetOrganizationTypeId = entity.TargetOrganizationTypeId,
            TargetOrganizationTypeName = entity.TargetOrganizationType?.Name,
            TargetFunctionRoleId = entity.TargetFunctionRoleId,
            TargetFunctionRoleName = entity.TargetFunctionRole?.Name,
            Fields = entity.Fields
                .Where(f => !f.IsDeleted && f.IsActive)
                .OrderBy(f => f.FieldOrder)
                .Select(RecordTypeFieldMapper.ToDto)
                .ToList()
        };
    }

    /// <summary>
    /// Construye una nueva entidad RecordType junto con sus campos hijos incluyendo soporte para FORMULA y MEMBER_SELECTION.
    /// </summary>
    public static RecordType ToEntity(RecordTypeCreateUpdateDto dto)
    {
        return new RecordType
        {
            Name = dto.Name.Trim(),
            Description = dto.Description?.Trim(),
            TargetOrganizationTypeId = dto.TargetOrganizationTypeId,
            TargetFunctionRoleId = dto.TargetFunctionRoleId,
            Fields = (dto.Fields ?? new List<RecordTypeFieldCreateUpdateDto>())
                .Select(f => new RecordTypeField
                {
                    Name = f.Name,
                    Label = f.Label,
                    DataType = f.DataType,
                    MemberSelectionLogic = f.MemberSelectionLogic,
                    IsFormula = f.IsFormula,
                    FormulaExpression = f.FormulaExpression,
                    IsRequired = f.IsRequired,
                    FieldOrder = f.FieldOrder,
                    IsActive = true
                })
                .ToList()
        };
    }

    /// <summary>
    /// Actualiza los atributos de cabecera y targeting de una plantilla de formulario existente.
    /// </summary>
    public static void UpdateEntity(RecordType entity, RecordTypeCreateUpdateDto dto)
    {
        entity.Name = dto.Name.Trim();
        entity.Description = dto.Description?.Trim();
        entity.TargetOrganizationTypeId = dto.TargetOrganizationTypeId;
        entity.TargetFunctionRoleId = dto.TargetFunctionRoleId;
    }
}