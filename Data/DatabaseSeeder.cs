using IglesiaBackend.Features.Members;
using IglesiaBackend.Features.OrganizationTypes;
using IglesiaBackend.Features.Settings;
using IglesiaBackend.Features.SystemRoles;
using IglesiaBackend.Features.Users;
using IglesiaBackend.Features.UserSystemRoles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace IglesiaBackend.Data;

/// <summary>
/// Sembrador idempotente de datos iniciales del sistema para despliegues nuevos o actualización de parámetros.
/// Garantiza roles oficiales, tipos base y parámetros globales sin hardcodear contraseñas en código fuente.
/// </summary>
public static class DatabaseSeeder
{
    /// <summary>
    /// Ejecuta el sembrado seguro de SystemRoles, OrganizationTypes, SystemSettings y SuperAdmin inicial.
    /// Solo inserta registros faltantes y lee credenciales iniciales exclusivamente desde configuración/variables de entorno.
    /// </summary>
    public static async Task SeedAsync(
        AppDbContext context,
        IConfiguration configuration,
        ILogger logger)
    {
        await SeedSystemRolesAsync(context);
        await SeedOrganizationTypesAsync(context);
        await SeedSystemSettingsAsync(context);
        await SeedInitialSuperAdminAsync(context, configuration, logger);
    }

    /// <summary>
    /// Asegura la existencia de los 3 roles oficiales del sistema (SuperAdmin, Admin y Lider).
    /// Mantiene el catálogo homologado y evita reintroducir roles obsoletos como User o Report.
    /// </summary>
    private static async Task SeedSystemRolesAsync(AppDbContext context)
    {
        var officialRoles = new (string Name, string Description)[]
        {
            ("SuperAdmin", "Control total de la instancia (único activo permitido)."),
            ("Admin", "Gestión administrativa sin borrado físico ni control sobre SuperAdmin."),
            ("Lider", "Acceso operativo acotado a su rama descendente.")
        };

        var existingNames = await context.SystemRoles
            .IgnoreQueryFilters()
            .Select(r => r.Name.ToLower())
            .ToListAsync();

        var added = false;
        foreach (var (name, description) in officialRoles)
        {
            if (!existingNames.Contains(name.ToLower()))
            {
                context.SystemRoles.Add(new SystemRole
                {
                    Name = name,
                    Description = description
                });
                added = true;
            }
        }

        if (added)
            await context.SaveChangesAsync();
    }

    /// <summary>
    /// Asegura el catálogo base de tipos organizacionales incluyendo Bloques Ministeriales.
    /// Permite clasificar el árbol eclesiástico sin cruzar formularios entre bloques y ministerios.
    /// </summary>
    private static async Task SeedOrganizationTypesAsync(AppDbContext context)
    {
        var baseTypes = new (string Key, string Name, string Description)[]
        {
            ("iglesia", "Iglesias", "Sedes principales, iglesias hijas y sedes en formación."),
            ("red", "Redes", "Agrupación pastoral de grupos de vida bajo facilitadores."),
            ("bloque_ministerial", "Bloques Ministeriales", "Agrupación superior de ministerios de servicio."),
            ("ministerio", "Ministerios", "Equipos de servicio específicos dentro de un bloque."),
            ("grupo_vida", "Grupos de vida", "Células o grupos pequeños en casas.")
        };

        var existingKeys = await context.OrganizationTypes
            .IgnoreQueryFilters()
            .Select(t => t.Key.ToLower())
            .ToListAsync();

        var added = false;
        foreach (var (key, name, description) in baseTypes)
        {
            if (!existingKeys.Contains(key))
            {
                context.OrganizationTypes.Add(new OrganizationType
                {
                    Key = key,
                    Name = name,
                    Description = description
                });
                added = true;
            }
        }

        if (added)
            await context.SaveChangesAsync();
    }

    /// <summary>
    /// Inserta únicamente las claves globales faltantes en SystemSettings sin sobrescribir valores ya configurados.
    /// Soporta la política de Cero Hardcode para marca blanca, cortes semanales, umbrales y paginación.
    /// </summary>
    private static async Task SeedSystemSettingsAsync(AppDbContext context)
    {
        var defaults = new (string Key, string Value, string Description)[]
        {
            ("APP_NAME", "Vida Plena Internacional", "Nombre visible de la iglesia en login y encabezados."),
            ("FIRST_DAY_OF_WEEK", "1", "Primer día de semana para reportes (1 = Lunes, 7 = Domingo)."),
            ("MIN_AUTHORITY_LEVEL_REPORTS", "80", "Nivel mínimo de AuthorityLevel para que un Lider acceda a Reportes y Tendencias."),
            ("REPORT_EDIT_WINDOW_HOURS", "24", "Horas permitidas para editar un reporte enviado en Bitácora."),
            ("SEARCH_MIN_CHARS", "3", "Mínimo de caracteres exigidos para consultas de búsqueda en servidor."),
            ("DEFAULT_PAGE_SIZE", "25", "Tamaño de página por defecto en listados paginados."),
            ("DEFAULT_BASE_ROLE_ID", "0", "ID del ChurchFunctionRole base asignado a miembros sin cargo específico.")
        };

        var existingKeys = await context.SystemSettings
            .Select(s => s.Key)
            .ToListAsync();

        var added = false;
        foreach (var (key, value, description) in defaults)
        {
            if (!existingKeys.Contains(key))
            {
                context.SystemSettings.Add(new SystemSetting
                {
                    Key = key,
                    Value = value,
                    Description = description
                });
                added = true;
            }
        }

        if (added)
            await context.SaveChangesAsync();
    }

    /// <summary>
    /// Crea el único SuperAdmin inicial cuando la instancia nace sin usuarios y las credenciales vienen por entorno.
    /// Evita contraseñas fijas en el repositorio y vincula correctamente Member, User y UserSystemRole.
    /// </summary>
    private static async Task SeedInitialSuperAdminAsync(
        AppDbContext context,
        IConfiguration configuration,
        ILogger logger)
    {
        if (await context.Users.IgnoreQueryFilters().AnyAsync())
            return;

        var username = configuration["Seed:SuperAdminUsername"];
        var password = configuration["Seed:SuperAdminPassword"];

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("Seed inicial de SuperAdmin omitido: defina Seed:SuperAdminUsername y Seed:SuperAdminPassword en variables de entorno.");
            return;
        }

        var superAdminRole = await context.SystemRoles
            .FirstAsync(r => r.Name == "SuperAdmin");

        var member = new Member
        {
            FirstName = configuration["Seed:SuperAdminFirstName"] ?? "Super",
            LastName = configuration["Seed:SuperAdminLastName"] ?? "Administrador"
        };
        context.Members.Add(member);
        await context.SaveChangesAsync();

        var hasher = new PasswordHasher<User>();
        var user = new User
        {
            Username = username.Trim(),
            MemberId = member.Id,
            IsActive = true
        };
        user.PasswordHash = hasher.HashPassword(user, password);

        context.Users.Add(user);
        await context.SaveChangesAsync();

        context.UserSystemRoles.Add(new UserSystemRole
        {
            UserId = user.Id,
            SystemRoleId = superAdminRole.Id
        });
        await context.SaveChangesAsync();
    }
}