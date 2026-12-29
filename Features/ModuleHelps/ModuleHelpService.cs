using IglesiaBackend.Shared.Extensions;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IglesiaBackend.Features.ModuleHelps;

/// <summary>
/// Servicio de negocio para administrar y consultar las guías de ayuda visual (botón "?") por módulo.
/// Valida formato snake_case de ModuleKey, arreglos JSONB válidos, URLs seguras y absorbe el mapeo a DTO.
/// </summary>
public class ModuleHelpService
{
    private static readonly Regex ModuleKeyRegex = new("^[a-z][a-z0-9_]*$", RegexOptions.Compiled);

    private readonly ModuleHelpRepository _repository;
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el servicio inyectando el repositorio concreto de ayudas y el accesor HTTP.
    /// </summary>
    public ModuleHelpService(
        ModuleHelpRepository repository,
        IHttpContextAccessor httpContextAccessor)
    {
        _repository = repository;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Lista las guías visibles (Admin/SuperAdmin ven también dadas de baja; Lider solo activas).
    /// </summary>
    public async Task<List<ModuleHelpDto>> GetAllAsync()
    {
        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;
        var items = await _repository.GetAllAsync(includeDeleted: isAdmin);
        return items.Select(MapToDto).ToList();
    }

    /// <summary>
    /// Obtiene una guía por ID ocultando registros dados de baja a usuarios operativos.
    /// </summary>
    public async Task<ModuleHelpDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        var isAdmin = _httpContextAccessor.HttpContext?.IsAdminOrSuperAdmin() == true;

        if (entity == null || (!isAdmin && entity.IsDeleted))
            return null;

        return MapToDto(entity);
    }

    /// <summary>
    /// Consulta la guía activa de una pantalla por su clave técnica (ej. "members_list", "registry_form").
    /// </summary>
    public async Task<ModuleHelpDto?> GetByKeyAsync(string moduleKey)
    {
        var normalizedKey = NormalizeModuleKey(moduleKey);
        var entity = await _repository.GetActiveByKeyAsync(normalizedKey);
        return entity == null ? null : MapToDto(entity);
    }

    /// <summary>
    /// Crea una nueva guía validando clave única en snake_case, pasos JSONB y URL de video segura.
    /// </summary>
    public async Task<ModuleHelpDto> CreateAsync(ModuleHelpCreateUpdateDto dto)
    {
        var normalizedKey = NormalizeModuleKey(dto.ModuleKey);
        var normalizedTitle = ValidateAndNormalizePayload(normalizedKey, dto);

        if (await _repository.ExistsActiveKeyAsync(normalizedKey))
            throw new InvalidOperationException($"Ya existe una guía activa registrada para el módulo '{normalizedKey}'.");

        var entity = new ModuleHelp
        {
            ModuleKey = normalizedKey,
            Title = normalizedTitle,
            StepsJson = dto.StepsJson,
            FaqJson = dto.FaqJson,
            VideoUrl = string.IsNullOrWhiteSpace(dto.VideoUrl) ? null : dto.VideoUrl.Trim()
        };

        await _repository.AddAsync(entity);
        return MapToDto(entity);
    }

    /// <summary>
    /// Actualiza una guía existente validando unicidad de clave técnica, arreglos JSONB y URL segura.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, ModuleHelpCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        var normalizedKey = NormalizeModuleKey(dto.ModuleKey);
        var normalizedTitle = ValidateAndNormalizePayload(normalizedKey, dto);

        if (await _repository.ExistsActiveKeyAsync(normalizedKey, excludeId: id))
            throw new InvalidOperationException($"Ya existe otra guía activa registrada para el módulo '{normalizedKey}'.");

        entity.ModuleKey = normalizedKey;
        entity.Title = normalizedTitle;
        entity.StepsJson = dto.StepsJson;
        entity.FaqJson = dto.FaqJson;
        entity.VideoUrl = string.IsNullOrWhiteSpace(dto.VideoUrl) ? null : dto.VideoUrl.Trim();

        await _repository.UpdateAsync(entity);
        return true;
    }

    /// <summary>
    /// Da de baja lógica a una guía de ayuda visual.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Restaura una guía eliminada lógicamente verificando que no exista otra guía activa con la misma clave.
    /// </summary>
    public async Task<bool> RestoreAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        if (await _repository.ExistsActiveKeyAsync(entity.ModuleKey, excludeId: id))
            throw new InvalidOperationException($"No se puede restaurar: ya existe otra guía activa con clave '{entity.ModuleKey}'.");

        entity.IsDeleted = false;
        await _repository.UpdateSimpleAsync(entity);
        return true;
    }

    /// <summary>
    /// Normaliza la clave técnica a minúsculas y valida formato snake_case permitido.
    /// </summary>
    private static string NormalizeModuleKey(string rawKey)
    {
        var normalized = (rawKey ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalized) || !ModuleKeyRegex.IsMatch(normalized))
            throw new ArgumentException("La clave del módulo debe estar en snake_case (solo minúsculas, números y guion bajo, iniciando con letra).");

        return normalized;
    }

    /// <summary>
    /// Valida título obligatorio, formato de arreglo en StepsJson/FaqJson y esquema seguro http/https en VideoUrl.
    /// </summary>
    private static string ValidateAndNormalizePayload(string normalizedKey, ModuleHelpCreateUpdateDto dto)
    {
        var title = dto.Title?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("El título de la guía es obligatorio.");

        if (dto.StepsJson == null || dto.StepsJson.RootElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException($"StepsJson para '{normalizedKey}' debe ser un arreglo JSON válido.");

        if (dto.FaqJson != null && dto.FaqJson.RootElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException($"FaqJson para '{normalizedKey}' debe ser un arreglo JSON válido o null.");

        if (!string.IsNullOrWhiteSpace(dto.VideoUrl))
        {
            var rawUrl = dto.VideoUrl.Trim();
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                throw new ArgumentException("La URL de video debe ser una dirección válida http:// o https://.");
            }
        }

        return title;
    }

    /// <summary>
    /// Proyecta la entidad ModuleHelp a ModuleHelpDto sin requerir un archivo Mapper independiente.
    /// </summary>
    private static ModuleHelpDto MapToDto(ModuleHelp entity) => new()
    {
        Id = entity.Id,
        ModuleKey = entity.ModuleKey,
        Title = entity.Title,
        StepsJson = entity.StepsJson,
        FaqJson = entity.FaqJson,
        VideoUrl = entity.VideoUrl,
        IsDeleted = entity.IsDeleted
    };
}