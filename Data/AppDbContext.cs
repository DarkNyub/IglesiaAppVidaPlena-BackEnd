using IglesiaBackend.Features.ChurchFunctionRoles;
using IglesiaBackend.Features.EventRecordTypes;
using IglesiaBackend.Features.Events;
using IglesiaBackend.Features.Members;
using IglesiaBackend.Features.ModuleHelps;
using IglesiaBackend.Features.OrganizationMembers;
using IglesiaBackend.Features.OrganizationStructures;
using IglesiaBackend.Features.OrganizationTypes;
using IglesiaBackend.Features.RecordTypeFields;
using IglesiaBackend.Features.RecordTypes;
using IglesiaBackend.Features.RegistryEvents;
using IglesiaBackend.Features.Reports;
using IglesiaBackend.Features.Settings;
using IglesiaBackend.Features.SystemRoles;
using IglesiaBackend.Features.Users;
using IglesiaBackend.Features.UserSystemRoles;
using IglesiaBackend.Shared.Entities;
using IglesiaBackend.Shared.Extensions;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using System.Text.Json;

namespace IglesiaBackend.Data;

/// <summary>
/// Contexto principal de Entity Framework Core para PostgreSQL.
/// Administra el esquema relacional, filtros globales de borrado lógico y auditoría automática en cada escritura.
/// </summary>
public class AppDbContext : DbContext
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// Inicializa el contexto con las opciones de Npgsql y el accesor HTTP para auditoría por usuario.
    /// </summary>
    public AppDbContext(
        DbContextOptions<AppDbContext> options,
        IHttpContextAccessor httpContextAccessor) : base(options)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    // --- ENTIDADES PRINCIPALES ---
    public DbSet<Member> Members { get; set; }
    public DbSet<User> Users { get; set; }

    // --- SEGURIDAD ---
    public DbSet<SystemRole> SystemRoles { get; set; }
    public DbSet<UserSystemRole> UserSystemRoles { get; set; }

    // --- ESTRUCTURA ORGANIZACIONAL ---
    public DbSet<OrganizationType> OrganizationTypes { get; set; }
    public DbSet<OrganizationStructure> OrganizationStructures { get; set; }
    public DbSet<ChurchFunctionRole> ChurchFunctionRoles { get; set; }
    public DbSet<OrganizationMember> OrganizationMembers { get; set; }

    // --- EVENTOS Y FORMULARIOS ---
    public DbSet<Event> Events { get; set; }
    public DbSet<RecordType> RecordTypes { get; set; }
    public DbSet<RecordTypeField> RecordTypeFields { get; set; }
    public DbSet<EventRecordType> EventRecordTypes { get; set; }

    // --- OPERACIÓN, REPORTES Y CONFIGURACIÓN ---
    public DbSet<RegistryEvent> RegistryEvents { get; set; }
    public DbSet<Report> Reports { get; set; }
    public DbSet<SystemSetting> SystemSettings { get; set; }
    public DbSet<ModuleHelp> ModuleHelps { get; set; }

    /// <summary>
    /// Configura restricciones, índices de rendimiento, borrado lógico global y tipos jsonb de PostgreSQL.
    /// Protege la integridad referencial histórica evitando borrados físicos en cascada.
    /// </summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // 1. Filtro global de borrado lógico (!IsDeleted) para toda entidad auditable
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(AuditableEntity).IsAssignableFrom(entityType.ClrType))
            {
                modelBuilder.Entity(entityType.ClrType)
                    .HasQueryFilter(ConvertFilterExpression(entityType.ClrType));
            }
        }

        // 2. Miembros: cédula única opcional e índice para búsqueda/paginación rápida
        modelBuilder.Entity<Member>(entity =>
        {
            entity.Property(m => m.ExtraData).HasColumnType("jsonb");

            entity.HasIndex(m => m.Document)
                  .IsUnique()
                  .HasDatabaseName("ix_members_document_unique")
                  .HasFilter("document IS NOT NULL AND is_deleted = false");

            entity.HasIndex(m => new { m.FirstName, m.LastName })
                  .HasDatabaseName("ix_members_full_name");
        });

        // 3. Usuarios: relación 1-a-1 estricta con Member y username único activo
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasOne(u => u.Member)
                  .WithOne(m => m.User)
                  .HasForeignKey<User>(u => u.MemberId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.Property(u => u.MustChangePassword).HasDefaultValue(false);

            entity.HasIndex(u => u.Username)
                  .IsUnique()
                  .HasDatabaseName("ix_users_username_unique")
                  .HasFilter("is_deleted = false");
        });

        // 4. Estructura organizacional auto-referenciada y membresías sin cascada física
        modelBuilder.Entity<OrganizationStructure>(entity =>
        {
            entity.HasOne(x => x.Parent)
                  .WithMany(x => x.Children)
                  .HasForeignKey(x => x.ParentId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrganizationMember>(entity =>
        {
            entity.HasOne(om => om.Member)
                  .WithMany(m => m.OrganizationMemberships)
                  .HasForeignKey(om => om.MemberId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // 5. Eventos y Bitácora (soporte multi-sombrero, "No hubo reunión" e índice anti N+1)
        modelBuilder.Entity<Event>()
            .Property(e => e.RecurringDays)
            .HasConversion<string>();

        modelBuilder.Entity<RegistryEvent>(entity =>
        {
            entity.Property(e => e.DataJson).HasColumnType("jsonb");
            entity.Property(e => e.IsNoMeeting).HasDefaultValue(false);

            entity.HasOne(e => e.OrganizationStructure)
                  .WithMany()
                  .HasForeignKey(e => e.OrganizationStructureId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(e => new { e.EventId, e.RecordTypeId, e.LeaderId, e.RegistryDate })
                  .HasDatabaseName("ix_registry_events_submission_lookup");
        });

        // 6. Reportes (configuración JSONB)
        modelBuilder.Entity<Report>()
            .Property(r => r.Configuration)
            .HasColumnType("jsonb")
            .HasConversion(
                v => v.RootElement.ToString(),
                v => JsonDocument.Parse(v, default)
            );

        // 7. Ayuda Visual por módulo (cero hardcode)
        modelBuilder.Entity<ModuleHelp>(entity =>
        {
            entity.HasIndex(h => h.ModuleKey)
                  .IsUnique()
                  .HasDatabaseName("ix_module_helps_module_key_unique")
                  .HasFilter("is_deleted = false");

            entity.Property(h => h.StepsJson).HasColumnType("jsonb");
            entity.Property(h => h.FaqJson).HasColumnType("jsonb");
        });
    }

    /// <summary>
    /// Construye dinámicamente la expresión lambda (e => !e.IsDeleted) para el filtro global de EF Core.
    /// Evita repetir la declaración manual del QueryFilter en cada entidad auditable.
    /// </summary>
    private static LambdaExpression ConvertFilterExpression(Type entityType)
    {
        var parameter = Expression.Parameter(entityType, "e");
        var property = Expression.Property(parameter, nameof(AuditableEntity.IsDeleted));
        var falseConstant = Expression.Constant(false);
        var equalExpression = Expression.Equal(property, falseConstant);
        return Expression.Lambda(equalExpression, parameter);
    }

    /// <summary>
    /// Intercepta el guardado para poblar automáticamente fechas/usuarios de auditoría y convertir borrados en soft delete.
    /// Garantiza trazabilidad uniforme en toda tabla heredada de AuditableEntity.
    /// </summary>
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var userId = _httpContextAccessor.HttpContext?.GetUserId();
        var now = DateTime.UtcNow;

        foreach (var entry in ChangeTracker.Entries<AuditableEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreateAt = now;
                    entry.Entity.IdUserCreateAt = userId;
                    entry.Entity.IsDeleted = false;
                    break;

                case EntityState.Modified:
                    entry.Property(e => e.CreateAt).IsModified = false;
                    entry.Property(e => e.IdUserCreateAt).IsModified = false;

                    var wasDeleted = entry.Property(e => e.IsDeleted).OriginalValue;
                    if (!wasDeleted && entry.Entity.IsDeleted)
                    {
                        entry.Entity.DeletedAt = now;
                        entry.Entity.IdUserDeletedAt = userId;
                    }
                    else if (wasDeleted && !entry.Entity.IsDeleted)
                    {
                        entry.Entity.DeletedAt = null;
                        entry.Entity.IdUserDeletedAt = null;
                        entry.Entity.UpdateAt = now;
                        entry.Entity.IdUserUpdateAt = userId;
                    }
                    else if (!entry.Entity.IsDeleted)
                    {
                        entry.Entity.UpdateAt = now;
                        entry.Entity.IdUserUpdateAt = userId;
                    }
                    break;
                case EntityState.Deleted:
                    entry.State = EntityState.Modified;
                    entry.Entity.IsDeleted = true;
                    entry.Entity.DeletedAt = now;
                    entry.Entity.IdUserDeletedAt = userId;
                    break;
            }
        }

        return await base.SaveChangesAsync(cancellationToken);
    }
}