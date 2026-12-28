using IglesiaBackend.Features.RegistryEvents.Dtos;
using System.Text.Json;

namespace IglesiaBackend.Features.RegistryEvents;

/// <summary>
/// Mapper estático concreto para registros de bitácora (RegistryEvent).
/// Proyecta nombres de relaciones, estructura exacta, bandera CanEdit y normaliza el JSON cuando no hubo reunión.
/// </summary>
public static class RegistryEventMapper
{
    /// <summary>
    /// Convierte un RegistryEvent en RegistryEventDto resolviendo el nombre real de estructura y el permiso de edición.
    /// </summary>
    public static RegistryEventDto ToDto(RegistryEvent entity, bool canEdit = false)
    {
        var resolvedStructureId = entity.OrganizationStructureId ?? entity.Event?.OrganizationStructureId;
        var resolvedStructureName = entity.OrganizationStructure?.Name
            ?? entity.Event?.OrganizationStructure?.Name;

        return new RegistryEventDto
        {
            Id = entity.Id,
            EventId = entity.EventId,
            EventName = entity.Event?.Name,
            RecordTypeId = entity.RecordTypeId,
            RecordTypeName = entity.RecordType?.Name,
            LeaderId = entity.LeaderId,
            LeaderName = entity.Leader != null
                ? $"{entity.Leader.FirstName} {entity.Leader.LastName}"
                : "Desconocido",
            OrganizationStructureId = resolvedStructureId,
            OrganizationStructureName = resolvedStructureName,
            RegistryDate = entity.RegistryDate,
            IsNoMeeting = entity.IsNoMeeting,
            NoMeetingReason = entity.NoMeetingReason,
            DataJson = entity.DataJson,
            CanEdit = canEdit,
            IsDeleted = entity.IsDeleted
        };
    }

    /// <summary>
    /// Construye una nueva entidad RegistryEvent asignando el LeaderId del JWT y la estructura resuelta en servidor.
    /// </summary>
    public static RegistryEvent ToEntity(RegistryEventCreateUpdateDto dto, int leaderId, int? resolvedStructureId)
    {
        return new RegistryEvent
        {
            EventId = dto.EventId,
            RecordTypeId = dto.RecordTypeId,
            LeaderId = leaderId,
            OrganizationStructureId = resolvedStructureId,
            RegistryDate = DateTime.UtcNow,
            IsNoMeeting = dto.IsNoMeeting,
            NoMeetingReason = dto.IsNoMeeting ? dto.NoMeetingReason?.Trim() : null,
            DataJson = dto.IsNoMeeting
                ? JsonDocument.Parse("{}")
                : (dto.DataJson ?? JsonDocument.Parse("{}"))
        };
    }

    /// <summary>
    /// Actualiza el contenido, estructura y motivo de un registro existente sin permitir cambiar EventId ni RecordTypeId.
    /// </summary>
    public static void UpdateEntity(RegistryEvent entity, RegistryEventCreateUpdateDto dto, int? resolvedStructureId)
    {
        entity.OrganizationStructureId = resolvedStructureId ?? entity.OrganizationStructureId;
        entity.IsNoMeeting = dto.IsNoMeeting;
        entity.NoMeetingReason = dto.IsNoMeeting ? dto.NoMeetingReason?.Trim() : null;
        entity.DataJson = dto.IsNoMeeting
            ? JsonDocument.Parse("{}")
            : (dto.DataJson ?? entity.DataJson);
    }
}