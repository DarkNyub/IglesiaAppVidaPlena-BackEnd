using IglesiaBackend.Features.OrganizationStructures;
using IglesiaBackend.Features.Reports.Dtos;
using IglesiaBackend.Shared.Extensions;

namespace IglesiaBackend.Features.Reports;

/// <summary>
/// Servicio de negocio para plantillas y ejecución de reportes dinámicos y gráficas de tendencias.
/// Valida acceso por MIN_AUTHORITY_LEVEL_REPORTS, resuelve visibilidad descendente y absorbe el mapeo directo a DTO.
/// </summary>
public class ReportService
{
    private readonly ReportRepository _repository;
    private readonly OrganizationStructureRepository _orgRepository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el servicio inyectando los repositorios concretos y el accesor HTTP de identidad.
    /// </summary>
    public ReportService(
        ReportRepository repository,
        OrganizationStructureRepository orgRepository,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _orgRepository = orgRepository;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Lista las plantillas de reportes verificando permiso de lectura y ocultando borradas a usuarios no administrativos.
    /// </summary>
    public async Task<List<ReportDto>> GetAllAsync()
    {
        var isAdmin = await EnsureCanAccessReportsAsync();
        var entities = await _repository.GetAllAsync();

        return entities
            .Where(r => isAdmin || !r.IsDeleted)
            .Select(MapToDto)
            .ToList();
    }

    /// <summary>
    /// Obtiene una plantilla de reporte por identificador validando el permiso de acceso del usuario actual.
    /// </summary>
    public async Task<ReportDto?> GetByIdAsync(int id)
    {
        var isAdmin = await EnsureCanAccessReportsAsync();
        var entity = await _repository.GetByIdAsync(id);

        if (entity == null || (!isAdmin && entity.IsDeleted))
            return null;

        return MapToDto(entity);
    }

    /// <summary>
    /// Crea una nueva plantilla de reporte en el Constructor de Reportes.
    /// </summary>
    public async Task<ReportDto> CreateAsync(ReportCreateUpdateDto dto)
    {
        var entity = new Report
        {
            Name = dto.Name.Trim(),
            Description = dto.Description?.Trim(),
            TypeReport = dto.TypeReport,
            Configuration = dto.Configuration
        };

        await _repository.AddAsync(entity);
        return MapToDto(entity);
    }

    /// <summary>
    /// Actualiza el nombre, descripción, tipo y configuración JSONB de una plantilla de reporte existente.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, ReportCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        entity.Name = dto.Name.Trim();
        entity.Description = dto.Description?.Trim();
        entity.TypeReport = dto.TypeReport;
        entity.Configuration = dto.Configuration;

        await _repository.UpdateAsync(entity);
        return true;
    }

    /// <summary>
    /// Da de baja lógica a una plantilla de reporte.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Restaura una plantilla de reporte previamente eliminada lógicamente.
    /// </summary>
    public async Task<bool> RestoreAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        entity.IsDeleted = false;
        await _repository.UpdateSimpleAsync(entity);
        return true;
    }

    /// <summary>
    /// Retorna las columnas disponibles de un RecordType validando que el usuario tenga acceso a reportería.
    /// </summary>
    public async Task<List<ReportColumnDto>> GetAvailableColumnsAsync(int recordTypeId)
    {
        await EnsureCanAccessReportsAsync();
        return await _repository.GetAvailableColumnsAsync(recordTypeId);
    }

    /// <summary>
    /// Ejecuta el reporte tabular semanal validando umbral AuthorityLevel y aislando la consulta a la rama del actor.
    /// </summary>
    public async Task<List<Dictionary<string, object>>> GenerateFlatReportAsync(DynamicReportRequestDto request)
    {
        var filterStructureIds = await ResolveFilterStructureIdsAsync(request.StructureId);
        return await _repository.GenerateFlatReportAsync(request, filterStructureIds);
    }

    /// <summary>
    /// Ejecuta las series semanales para gráficas validando umbral AuthorityLevel y aislando la rama del actor.
    /// </summary>
    public async Task<List<ChartSeriesDto>> GenerateChartDataAsync(DynamicReportRequestDto request)
    {
        var filterStructureIds = await ResolveFilterStructureIdsAsync(request.StructureId);
        return await _repository.GenerateChartDataAsync(request, filterStructureIds);
    }

    /// <summary>
    /// Valida que el actor sea SuperAdmin/Admin o un Lider cuyo AuthorityLevel alcance MIN_AUTHORITY_LEVEL_REPORTS.
    /// Retorna true cuando el usuario es Admin o SuperAdmin.
    /// </summary>
    private async Task<bool> EnsureCanAccessReportsAsync()
    {
        var context = _httpContextAccessor.HttpContext
            ?? throw new UnauthorizedAccessException("Contexto de usuario no disponible.");

        if (context.IsAdminOrSuperAdmin())
            return true;

        var memberId = context.GetMemberId()
            ?? throw new UnauthorizedAccessException("Tu cuenta no tiene un perfil de miembro asociado para consultar reportes.");

        var minRequiredLevel = await _repository.GetMinAuthorityLevelReportsAsync();
        var memberMaxLevel = await _repository.GetMaxAuthorityLevelForMemberAsync(memberId);

        if (memberMaxLevel < minRequiredLevel)
            throw new UnauthorizedAccessException($"Acceso restringido: se requiere nivel de autoridad {minRequiredLevel} o superior para consultar reportes y tendencias.");

        return false;
    }

    /// <summary>
    /// Resuelve y recorta las estructuras del filtro contra la rama descendente autorizada del usuario (anti-BOLA).
    /// </summary>
    private async Task<List<int>?> ResolveFilterStructureIdsAsync(int? requestedStructureId)
    {
        var isAdmin = await EnsureCanAccessReportsAsync();
        List<int>? allowedIds = null;

        if (!isAdmin)
        {
            var memberId = _httpContextAccessor.HttpContext!.GetMemberId()!.Value;
            allowedIds = await _orgRepository.GetDescendingStructureIdsAsync(memberId);
            if (allowedIds.Count == 0)
                return new List<int>();
        }

        if (requestedStructureId.HasValue && requestedStructureId.Value > 0)
        {
            var requestedTree = await _orgRepository.GetTreeByIdAsync(requestedStructureId.Value);
            if (requestedTree == null)
                return new List<int>();

            var requestedSubtreeIds = FlattenTreeIds(requestedTree);

            if (allowedIds != null)
            {
                var allowedSet = allowedIds.ToHashSet();
                var intersection = requestedSubtreeIds.Where(id => allowedSet.Contains(id)).ToList();

                if (intersection.Count == 0)
                    throw new UnauthorizedAccessException("No tiene permisos para consultar reportes de una estructura fuera de su rama organizacional.");

                return intersection;
            }

            return requestedSubtreeIds;
        }

        return allowedIds;
    }

    /// <summary>
    /// Aplana los identificadores de un sub-árbol organizacional ya cargado en memoria mediante recorrido en pila.
    /// </summary>
    private static List<int> FlattenTreeIds(OrganizationStructure root)
    {
        var ids = new List<int>();
        var stack = new Stack<OrganizationStructure>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            ids.Add(node.Id);
            foreach (var child in node.Children)
                stack.Push(child);
        }

        return ids;
    }

    /// <summary>
    /// Proyecta Report a ReportDto sin requerir un archivo Mapper separado.
    /// </summary>
    private static ReportDto MapToDto(Report entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        Description = entity.Description,
        TypeReport = entity.TypeReport,
        Configuration = entity.Configuration,
        IsDeleted = entity.IsDeleted
    };
}