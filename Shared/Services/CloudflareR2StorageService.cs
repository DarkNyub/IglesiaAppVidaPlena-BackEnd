using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace IglesiaBackend.Shared.Services;

/// <summary>
/// Servicio concreto de almacenamiento de imágenes sobre Cloudflare R2 privado mediante SDK compatible con S3.
/// Valida magic bytes, tamaño máximo y prefijos permitidos, sirviendo fotos privadas solo a través del proxy autenticado.
/// </summary>
public class CloudflareR2StorageService
{
    private const int MaxFileSizeBytes = 5 * 1024 * 1024; // 5 MB

    private static readonly HashSet<string> AllowedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "system",
        "members",
        "structures",
        "evidences"
    };

    private readonly string _accountId;
    private readonly string _accessKeyId;
    private readonly string _secretAccessKey;
    private readonly string _bucketName;
    private readonly string _publicBaseUrl;

    /// <summary>
    /// Inicializa el servicio leyendo la sección CloudflareR2 desde configuración/variables de entorno.
    /// </summary>
    public CloudflareR2StorageService(IConfiguration config)
    {
        _accountId = config["CloudflareR2:AccountId"]?.Trim() ?? string.Empty;
        _accessKeyId = config["CloudflareR2:AccessKeyId"]?.Trim() ?? string.Empty;
        _secretAccessKey = config["CloudflareR2:SecretAccessKey"]?.Trim() ?? string.Empty;
        _bucketName = config["CloudflareR2:BucketName"]?.Trim() ?? string.Empty;
        _publicBaseUrl = (config["CloudflareR2:PublicBaseUrl"]?.Trim() ?? string.Empty).TrimEnd('/');
    }

    /// <summary>
    /// Valida, decodifica y sube una imagen en Base64 al bucket privado de Cloudflare R2.
    /// Retorna ruta pública para activos de login (system) y ruta privada autenticada para miembros, estructuras y evidencias.
    /// </summary>
    public async Task<string> UploadImageAsync(string base64Image, string folderName, string fileName)
    {
        if (string.IsNullOrWhiteSpace(base64Image))
            throw new ArgumentException("La imagen en Base64 es requerida.");

        var normalizedFolder = (folderName ?? string.Empty).Trim().ToLowerInvariant();
        if (!AllowedFolders.Contains(normalizedFolder))
            throw new ArgumentException($"Carpeta de almacenamiento '{folderName}' no permitida.");

        var cleanBase64 = base64Image.Contains(',')
            ? base64Image[(base64Image.IndexOf(',') + 1)..]
            : base64Image;

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(cleanBase64.Trim());
        }
        catch (FormatException)
        {
            throw new ArgumentException("El contenido Base64 de la imagen no es válido.");
        }

        if (bytes.Length == 0 || bytes.Length > MaxFileSizeBytes)
            throw new ArgumentException("La imagen está vacía o supera el tamaño máximo permitido (5 MB).");

        var (contentType, extension) = DetectAndValidateImageType(bytes);
        var safeBaseName = Path.GetFileNameWithoutExtension(fileName ?? "image");
        safeBaseName = new string(safeBaseName.Where(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-').ToArray());
        if (string.IsNullOrWhiteSpace(safeBaseName))
            safeBaseName = "image";

        var objectKey = $"{normalizedFolder}/{Guid.NewGuid():N}_{safeBaseName}{extension}";

        using var client = CreateClient();
        using var stream = new MemoryStream(bytes);

        var request = new PutObjectRequest
        {
            BucketName = _bucketName,
            Key = objectKey,
            InputStream = stream,
            ContentType = contentType,
            DisablePayloadSigning = true,
            DisableDefaultChecksumValidation = true
        };

        await client.PutObjectAsync(request);

        if (normalizedFolder == "system")
        {
            return !string.IsNullOrWhiteSpace(_publicBaseUrl)
                ? $"{_publicBaseUrl}/{objectKey}"
                : $"media/public/{objectKey}";
        }

        return $"media/private/{objectKey}";
    }

    /// <summary>
    /// Descarga un objeto almacenado en Cloudflare R2 validando la clave contra path traversal y prefijos no autorizados.
    /// Retorna null si el archivo no existe en el bucket.
    /// </summary>
    public async Task<(byte[] Bytes, string ContentType)?> GetObjectAsync(string objectKey)
    {
        var normalizedKey = ValidateObjectKey(objectKey);

        using var client = CreateClient();
        try
        {
            using var response = await client.GetObjectAsync(new GetObjectRequest
            {
                BucketName = _bucketName,
                Key = normalizedKey
            });

            using var memory = new MemoryStream();
            await response.ResponseStream.CopyToAsync(memory);

            var contentType = string.IsNullOrWhiteSpace(response.Headers.ContentType)
                ? "application/octet-stream"
                : response.Headers.ContentType;

            return (memory.ToArray(), contentType);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary>
    /// Valida que una clave de objeto sea segura (sin path traversal) y pertenezca a una carpeta autorizada.
    /// </summary>
    public static string ValidateObjectKey(string rawKey)
    {
        var key = (rawKey ?? string.Empty).Trim().TrimStart('/');
        if (string.IsNullOrWhiteSpace(key)
            || key.Contains("..", StringComparison.Ordinal)
            || key.Contains('\\')
            || key.Any(char.IsControl))
        {
            throw new ArgumentException("Ruta de archivo inválida.");
        }

        var slashIndex = key.IndexOf('/');
        if (slashIndex <= 0)
            throw new ArgumentException("La ruta de archivo debe incluir una carpeta válida.");

        var folder = key[..slashIndex];
        if (!AllowedFolders.Contains(folder))
            throw new ArgumentException("Acceso a carpeta no autorizada.");

        return key;
    }

    /// <summary>
    /// Detecta y valida el tipo real de imagen por magic bytes (JPEG, PNG o WebP) para bloquear archivos maliciosos.
    /// </summary>
    public static (string ContentType, string Extension) DetectAndValidateImageType(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return ("image/jpeg", ".jpg");

        if (bytes.Length >= 8
            && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
            return ("image/png", ".png");

        if (bytes.Length >= 12
            && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
            && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
            return ("image/webp", ".webp");

        throw new ArgumentException("Formato de imagen no soportado. Use únicamente JPG, PNG o WebP.");
    }

    /// <summary>
    /// Instancia el cliente S3 apuntando al endpoint oficial de Cloudflare R2 con ForcePathStyle activado.
    /// </summary>
    private AmazonS3Client CreateClient()
    {
        if (string.IsNullOrWhiteSpace(_accountId)
            || string.IsNullOrWhiteSpace(_accessKeyId)
            || string.IsNullOrWhiteSpace(_secretAccessKey)
            || string.IsNullOrWhiteSpace(_bucketName))
        {
            throw new InvalidOperationException("CloudflareR2 no está configurado. Defina AccountId, AccessKeyId, SecretAccessKey y BucketName.");
        }

        var credentials = new BasicAWSCredentials(_accessKeyId, _secretAccessKey);
        var config = new AmazonS3Config
        {
            ServiceURL = $"https://{_accountId}.r2.cloudflarestorage.com",
            ForcePathStyle = true
        };

        return new AmazonS3Client(credentials, config);
    }
}