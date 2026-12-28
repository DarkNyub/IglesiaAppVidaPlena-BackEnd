using IglesiaBackend.Data;
using IglesiaBackend.Features.Reports.Dtos;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.Json;

namespace IglesiaBackend.Features.Reports;

/// <summary>
/// Repositorio concreto para plantillas de reportes, consultas tabulares semanales y series de tendencias.
/// Opera 100% en enteros (long), respeta FIRST_DAY_OF_WEEK desde SystemSettings y prioriza OrganizationStructureId real.
/// </summary>
public class ReportRepository
{
    private readonly AppDbContext _context;

    /// <summary>
    /// Inicializa el repositorio con el contexto de base de datos PostgreSQL.
    /// </summary>
    public ReportRepository(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Lista las plantillas de reportes ordenadas de la más reciente a la más antigua.
    /// </summary>
    public async Task<List<Report>> GetAllAsync()
    {
        return await _context.Reports
            .AsNoTracking()
            .IgnoreQueryFilters()
            .OrderByDescending(r => r.Id)
            .ToListAsync();
    }

    /// <summary>
    /// Obtiene una plantilla de reporte por identificador incluyendo registros en soft delete para administración.
    /// </summary>
    public async Task<Report?> GetByIdAsync(int id)
    {
        return await _context.Reports
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.Id == id);
    }

    /// <summary>
    /// Inserta una nueva plantilla de reporte en PostgreSQL.
    /// </summary>
    public async Task AddAsync(Report entity)
    {
        _context.Reports.Add(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Persiste modificaciones sobre una plantilla de reporte existente.
    /// </summary>
    public async Task UpdateAsync(Report entity)
    {
        _context.Reports.Update(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Ejecuta el borrado lógico de la plantilla mediante el interceptor de AppDbContext.
    /// </summary>
    public async Task DeleteAsync(Report entity)
    {
        _context.Reports.Remove(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Persiste cambios simples como restauración lógica de una plantilla.
    /// </summary>
    public async Task UpdateSimpleAsync(Report entity)
    {
        _context.Reports.Update(entity);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Lee desde SystemSettings el umbral mínimo de AuthorityLevel que autoriza al rol Lider a consultar reportes.
    /// </summary>
    public async Task<int> GetMinAuthorityLevelReportsAsync()
    {
        var rawValue = await _context.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == "MIN_AUTHORITY_LEVEL_REPORTS")
            .Select(s => s.Value)
            .FirstOrDefaultAsync();

        return int.TryParse(rawValue, out var level) ? level : 80;
    }

    /// <summary>
    /// Obtiene el mayor AuthorityLevel activo de un miembro para validar su acceso a reportes y tendencias.
    /// </summary>
    public async Task<int> GetMaxAuthorityLevelForMemberAsync(int memberId)
    {
        var levels = await _context.OrganizationMembers
            .AsNoTracking()
            .Where(om => om.MemberId == memberId
                && om.IsActive
                && !om.IsDeleted
                && om.ChurchFunctionRole != null
                && !om.ChurchFunctionRole.IsDeleted)
            .Select(om => om.ChurchFunctionRole!.AuthorityLevel)
            .ToListAsync();

        return levels.Count == 0 ? 0 : levels.Max();
    }

    /// <summary>
    /// Lee desde SystemSettings el día de inicio de semana (1 = Lunes, 7 = Domingo) para agrupar cortes semanales.
    /// </summary>
    public async Task<DayOfWeek> GetFirstDayOfWeekAsync()
    {
        var rawValue = await _context.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == "FIRST_DAY_OF_WEEK")
            .Select(s => s.Value)
            .FirstOrDefaultAsync();

        return rawValue == "7" ? DayOfWeek.Sunday : DayOfWeek.Monday;
    }

    /// <summary>
    /// Retorna las columnas fijas y dinámicas activas disponibles para diseñar reportes sobre un RecordType.
    /// </summary>
    public async Task<List<ReportColumnDto>> GetAvailableColumnsAsync(int recordTypeId)
    {
        var columns = new List<ReportColumnDto>
        {
            new() { Key = "registryDate", Label = "Fecha de Registro", IsDynamic = false, IsRequired = true },
            new() { Key = "eventName", Label = "Evento", IsDynamic = false, IsRequired = true },
            new() { Key = "structureName", Label = "Red / Estructura", IsDynamic = false, IsRequired = true },
            new() { Key = "leaderName", Label = "Líder Responsable", IsDynamic = false, IsRequired = true }
        };

        var dynamicFields = await _context.RecordTypeFields
            .AsNoTracking()
            .Where(f => f.RecordTypeId == recordTypeId && !f.IsDeleted && f.IsActive)
            .OrderBy(f => f.FieldOrder)
            .Select(f => new ReportColumnDto
            {
                Key = f.Name,
                Label = f.Label,
                IsDynamic = true,
                IsRequired = false,
                DataType = f.DataType.ToUpper()
            })
            .ToListAsync();

        columns.AddRange(dynamicFields.GroupBy(f => f.Key).Select(g => g.First()));
        return columns;
    }

    /// <summary>
    /// Genera la matriz semanal con subtotales por semana y total general en enteros puros (long).
    /// Recibe filterStructureIds ya validado contra la rama descendente del usuario autenticado.
    /// </summary>
    public async Task<List<Dictionary<string, object>>> GenerateFlatReportAsync(
        DynamicReportRequestDto request,
        List<int>? filterStructureIds)
    {
        var resultData = new List<Dictionary<string, object>>();
        var columnLabels = await GetAvailableColumnsAsync(request.RecordTypeId);
        var labelMap = columnLabels.ToDictionary(c => c.Key, c => c.Label);
        var firstDayOfWeek = await GetFirstDayOfWeekAsync();

        var rawData = await LoadFilteredRegistryEventsAsync(request, filterStructureIds);
        if (rawData.Count == 0)
            return resultData;

        var groupedByWeek = rawData
            .GroupBy(row =>
            {
                var (startOfWeek, endOfWeek) = GetWeekBounds(row.RegistryDate.ToLocalTime(), firstDayOfWeek);
                return new
                {
                    Start = startOfWeek,
                    Tag = $"Semana ({startOfWeek:dd/MM} al {endOfWeek:dd/MM})"
                };
            })
            .OrderBy(g => g.Key.Start)
            .ToList();

        var numericColumns = new HashSet<string>();

        foreach (var weekGroup in groupedByWeek)
        {
            var weekTag = weekGroup.Key.Tag;
            var weekTotals = new Dictionary<string, long>();

            foreach (var row in weekGroup)
            {
                var flatRow = new Dictionary<string, object>
                {
                    ["Semana"] = weekTag
                };

                var jsonElements = row.DataJson.RootElement;
                var regDate = row.RegistryDate.ToLocalTime();
                var structureName = row.OrganizationStructure?.Name
                    ?? row.Event?.OrganizationStructure?.Name
                    ?? "General";

                foreach (var colKey in request.SelectedColumns)
                {
                    var headerLabel = labelMap.TryGetValue(colKey, out var lbl) ? lbl : colKey;

                    if (colKey == "registryDate")
                        flatRow[headerLabel] = regDate.ToString("yyyy-MM-dd HH:mm");
                    else if (colKey == "eventName")
                        flatRow[headerLabel] = row.Event?.Name ?? "N/A";
                    else if (colKey == "structureName")
                        flatRow[headerLabel] = structureName;
                    else if (colKey == "leaderName")
                        flatRow[headerLabel] = row.Leader != null ? $"{row.Leader.FirstName} {row.Leader.LastName}" : "N/A";
                    else if (row.IsNoMeeting)
                        flatRow[headerLabel] = string.IsNullOrWhiteSpace(row.NoMeetingReason) ? "No hubo reunión" : $"No hubo reunión ({row.NoMeetingReason})";
                    else if (jsonElements.TryGetProperty(colKey, out var element))
                    {
                        if (TryReadAsInt64(element, out var intValue))
                        {
                            flatRow[headerLabel] = intValue;
                            numericColumns.Add(headerLabel);
                            weekTotals[headerLabel] = weekTotals.GetValueOrDefault(headerLabel) + intValue;
                        }
                        else if (element.ValueKind == JsonValueKind.True)
                            flatRow[headerLabel] = "Sí";
                        else if (element.ValueKind == JsonValueKind.False)
                            flatRow[headerLabel] = "No";
                        else
                            flatRow[headerLabel] = element.ToString();
                    }
                    else
                    {
                        flatRow[headerLabel] = "";
                    }
                }

                resultData.Add(flatRow);
            }

            var subtotalRow = new Dictionary<string, object>
            {
                ["Semana"] = $"SUBTOTAL {weekTag}"
            };

            foreach (var colKey in request.SelectedColumns)
            {
                var headerLabel = labelMap.TryGetValue(colKey, out var lbl) ? lbl : colKey;
                subtotalRow[headerLabel] = numericColumns.Contains(headerLabel)
                    ? weekTotals.GetValueOrDefault(headerLabel, 0L)
                    : "";
            }

            resultData.Add(subtotalRow);
        }

        var grandTotalRow = new Dictionary<string, object>
        {
            ["Semana"] = "TOTAL GENERAL DEL PERÍODO"
        };

        foreach (var colKey in request.SelectedColumns)
        {
            var headerLabel = labelMap.TryGetValue(colKey, out var lbl) ? lbl : colKey;

            if (numericColumns.Contains(headerLabel))
            {
                long grandTotal = 0;
                foreach (var row in resultData)
                {
                    if (row["Semana"].ToString()!.StartsWith("SUBTOTAL", StringComparison.Ordinal)
                        && row.TryGetValue(headerLabel, out var val)
                        && val is long lVal)
                    {
                        grandTotal += lVal;
                    }
                }
                grandTotalRow[headerLabel] = grandTotal;
            }
            else
            {
                grandTotalRow[headerLabel] = "";
            }
        }

        resultData.Add(grandTotalRow);
        return resultData;
    }

    /// <summary>
    /// Genera las series semanales ordenadas cronológicamente para gráficas de tendencias usando enteros puros (long).
    /// </summary>
    public async Task<List<ChartSeriesDto>> GenerateChartDataAsync(
        DynamicReportRequestDto request,
        List<int>? filterStructureIds)
    {
        var resultData = new List<ChartSeriesDto>();
        var columnLabels = await GetAvailableColumnsAsync(request.RecordTypeId);
        var labelMap = columnLabels.ToDictionary(c => c.Key, c => c.Label);
        var firstDayOfWeek = await GetFirstDayOfWeekAsync();

        var rawData = await LoadFilteredRegistryEventsAsync(request, filterStructureIds);
        if (rawData.Count == 0)
            return resultData;

        var groupedByWeek = rawData
            .Where(r => !r.IsNoMeeting)
            .GroupBy(row =>
            {
                var (startOfWeek, endOfWeek) = GetWeekBounds(row.RegistryDate.ToLocalTime(), firstDayOfWeek);
                return new
                {
                    Start = startOfWeek,
                    Label = $"{startOfWeek:dd/MM}\n{endOfWeek:dd/MM}"
                };
            })
            .OrderBy(g => g.Key.Start)
            .ToList();

        foreach (var group in groupedByWeek)
        {
            var series = new ChartSeriesDto { GroupName = group.Key.Label };

            foreach (var row in group)
            {
                var jsonElements = row.DataJson.RootElement;
                foreach (var colKey in request.SelectedColumns)
                {
                    var headerLabel = labelMap.TryGetValue(colKey, out var lbl) ? lbl : colKey;

                    if (jsonElements.TryGetProperty(colKey, out var element) && TryReadAsInt64(element, out var intValue))
                    {
                        series.Metrics[headerLabel] = series.Metrics.GetValueOrDefault(headerLabel) + intValue;
                    }
                }
            }

            if (series.Metrics.Count > 0)
                resultData.Add(series);
        }

        return resultData;
    }

    /// <summary>
    /// Carga los RegistryEvents filtrados por plantilla, evento, fechas y estructuras permitidas sin duplicar árbol BFS.
    /// </summary>
    private async Task<List<RegistryEvents.RegistryEvent>> LoadFilteredRegistryEventsAsync(
        DynamicReportRequestDto request,
        List<int>? filterStructureIds)
    {
        var query = _context.RegistryEvents
            .AsNoTracking()
            .AsSplitQuery()
            .Include(x => x.Event)
                .ThenInclude(e => e!.OrganizationStructure)
            .Include(x => x.OrganizationStructure)
            .Include(x => x.Leader)
            .Where(x => x.RecordTypeId == request.RecordTypeId && !x.IsDeleted);

        if (request.EventId.HasValue && request.EventId.Value > 0)
            query = query.Where(x => x.EventId == request.EventId.Value);

        if (request.StartDate.HasValue)
            query = query.Where(x => x.RegistryDate >= request.StartDate.Value);

        if (request.EndDate.HasValue)
        {
            var endOfDay = request.EndDate.Value.Date.AddDays(1).AddTicks(-1);
            query = query.Where(x => x.RegistryDate <= endOfDay);
        }

        if (filterStructureIds != null)
        {
            if (filterStructureIds.Count == 0)
                return new List<RegistryEvents.RegistryEvent>();

            var validLeaderIds = await _context.OrganizationMembers
                .AsNoTracking()
                .Where(om => om.IsActive && !om.IsDeleted && filterStructureIds.Contains(om.OrganizationStructureId))
                .Select(om => om.MemberId)
                .Distinct()
                .ToListAsync();

            query = query.Where(x =>
                (x.OrganizationStructureId.HasValue && filterStructureIds.Contains(x.OrganizationStructureId.Value)) ||
                (!x.OrganizationStructureId.HasValue && x.Event != null && x.Event.OrganizationStructureId.HasValue && filterStructureIds.Contains(x.Event.OrganizationStructureId.Value)) ||
                (!x.OrganizationStructureId.HasValue && (x.Event == null || !x.Event.OrganizationStructureId.HasValue) && validLeaderIds.Contains(x.LeaderId)));
        }

        return await query
            .OrderBy(x => x.RegistryDate)
            .ToListAsync();
    }

    /// <summary>
    /// Calcula la fecha de inicio y fin de semana respetando el día configurado en SystemSettings (Lunes o Domingo).
    /// </summary>
    private static (DateTime Start, DateTime End) GetWeekBounds(DateTime localDate, DayOfWeek firstDayOfWeek)
    {
        var diff = (7 + (localDate.DayOfWeek - firstDayOfWeek)) % 7;
        var start = localDate.Date.AddDays(-diff);
        return (start, start.AddDays(6));
    }

    /// <summary>
    /// Extrae un valor entero (long) desde JsonElement redondeando hacia arriba con Ceiling ante registros decimales heredados.
    /// </summary>
    private static bool TryReadAsInt64(JsonElement element, out long value)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            if (element.TryGetInt64(out value))
                return true;

            if (element.TryGetDecimal(out var decValue))
            {
                value = (long)Math.Ceiling(decValue);
                return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.String)
        {
            var raw = element.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                    return true;

                if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var decValue))
                {
                    value = (long)Math.Ceiling(decValue);
                    return true;
                }
            }
        }

        value = 0;
        return false;
    }
}