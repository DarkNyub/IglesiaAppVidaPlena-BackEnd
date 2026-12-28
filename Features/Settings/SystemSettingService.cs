using IglesiaBackend.Shared.Services;

namespace IglesiaBackend.Features.Settings;

/// <summary>
/// Servicio de configuración global de la iglesia y Marca Blanca sobre la tabla SystemSettings.
/// Protege la exposición pública con lista blanca y gestiona los activos visuales globales en Cloudflare R2.
/// </summary>
public class SettingsService
{
    private static readonly HashSet<string> PublicAllowedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "APP_NAME",
        "sys_login_logo",
        "sys_default_member",
        "sys_default_org",
        "FIRST_DAY_OF_WEEK",
        "SEARCH_MIN_CHARS",
        "DEFAULT_PAGE_SIZE"
    };

    private static readonly HashSet<string> AllowedImageKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "sys_login_logo",
        "sys_default_member",
        "sys_default_org"
    };

    private readonly SettingsRepository _repository;
    private readonly CloudflareR2StorageService _storage;

    /// <summary>
    /// Inicializa el servicio inyectando el repositorio de parámetros y el servicio concreto de Cloudflare R2.
    /// </summary>
    public SettingsService(SettingsRepository repository, CloudflareR2StorageService storage)
    {
        _repository = repository;
        _storage = storage;
    }

    /// <summary>
    /// Retorna únicamente las claves seguras autorizadas para carga anónima en Login y arranque de la app.
    /// </summary>
    public async Task<List<SettingDto>> GetPublicSettingsAsync()
    {
        var settings = await _repository.GetAllAsync();
        return settings
            .Where(s => PublicAllowedKeys.Contains(s.Key))
            .Select(s => new SettingDto { Key = s.Key, Value = s.Value })
            .ToList();
    }

    /// <summary>
    /// Retorna la totalidad de parámetros globales del sistema para gestión administrativa autenticada.
    /// </summary>
    public async Task<List<SettingDto>> GetAllSettingsAsync()
    {
        var settings = await _repository.GetAllAsync();
        return settings
            .OrderBy(s => s.Key)
            .Select(s => new SettingDto { Key = s.Key, Value = s.Value })
            .ToList();
    }

    /// <summary>
    /// Actualiza en lote uno o más parámetros globales validando formato, rango y longitud de cada clave.
    /// </summary>
    public async Task<List<SettingDto>> UpsertSettingsAsync(List<SettingDto> items)
    {
        if (items == null || items.Count == 0)
            throw new ArgumentException("Debe enviar al menos un parámetro de configuración.");

        foreach (var item in items)
        {
            var key = item.Key?.Trim() ?? string.Empty;
            var value = item.Value?.Trim() ?? string.Empty;

            ValidateSetting(key, value);
            await _repository.UpsertAsync(key, value);
        }

        return await GetAllSettingsAsync();
    }

    /// <summary>
    /// Sube uno de los tres activos gráficos globales permitidos a Cloudflare R2 y persiste su ruta en SystemSettings.
    /// </summary>
    public async Task<string> UploadAndSaveImageAsync(string base64Image, string typeKey)
    {
        if (string.IsNullOrWhiteSpace(base64Image))
            throw new ArgumentException("La imagen en Base64 es requerida.");

        var normalizedKey = typeKey?.Trim() ?? string.Empty;
        if (!AllowedImageKeys.Contains(normalizedKey))
            throw new ArgumentException("Tipo de imagen de sistema no permitido. Use sys_login_logo, sys_default_member o sys_default_org.");

        var fileName = $"{normalizedKey}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.jpg";
        var url = await _storage.UploadImageAsync(base64Image, "system", fileName);

        await _repository.UpsertAsync(normalizedKey, url);
        return url;
    }

    /// <summary>
    /// Valida reglas de dominio sobre claves conocidas para evitar valores corruptos en reglas críticas del sistema.
    /// </summary>
    private static void ValidateSetting(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 50)
            throw new ArgumentException("La clave del parámetro es obligatoria y no puede superar 50 caracteres.");

        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"El valor del parámetro '{key}' no puede estar vacío.");

        switch (key.ToUpperInvariant())
        {
            case "FIRST_DAY_OF_WEEK":
                if (value != "1" && value != "7")
                    throw new ArgumentException("FIRST_DAY_OF_WEEK solo acepta '1' (Lunes) o '7' (Domingo).");
                break;

            case "MIN_AUTHORITY_LEVEL_REPORTS":
                if (!int.TryParse(value, out var authLevel) || authLevel < 0 || authLevel > 100)
                    throw new ArgumentException("MIN_AUTHORITY_LEVEL_REPORTS debe ser un entero entre 0 y 100.");
                break;

            case "REPORT_EDIT_WINDOW_HOURS":
                if (!int.TryParse(value, out var hours) || hours < 0 || hours > 168)
                    throw new ArgumentException("REPORT_EDIT_WINDOW_HOURS debe ser un entero entre 0 y 168 horas.");
                break;

            case "SEARCH_MIN_CHARS":
                if (!int.TryParse(value, out var minChars) || minChars < 1 || minChars > 10)
                    throw new ArgumentException("SEARCH_MIN_CHARS debe ser un entero entre 1 y 10.");
                break;

            case "DEFAULT_PAGE_SIZE":
                if (!int.TryParse(value, out var pageSize) || pageSize < 5 || pageSize > 200)
                    throw new ArgumentException("DEFAULT_PAGE_SIZE debe ser un entero entre 5 y 200.");
                break;

            case "DEFAULT_BASE_ROLE_ID":
                if (!int.TryParse(value, out var roleId) || roleId < 0)
                    throw new ArgumentException("DEFAULT_BASE_ROLE_ID debe ser un entero mayor o igual a 0.");
                break;
        }
    }
}