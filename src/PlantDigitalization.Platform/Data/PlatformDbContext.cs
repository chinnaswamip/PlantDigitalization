using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Organisation;
using PlantDigitalization.Platform.Portal;

namespace PlantDigitalization.Platform.Data;

/// <summary>Core schema shared by every module: identity, organisation, access and audit.</summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public const string Schema = "platform";

    public DbSet<Plant> Plants => Set<Plant>();
    public DbSet<Section> Sections => Set<Section>();
    public DbSet<Line> Lines => Set<Line>();
    /// <summary>Before the portal: role keys per user. Copied into <see cref="PortalUserRoles"/> by the PortalCore migration and no longer read; kept until dropping it is approved.</summary>
    public DbSet<UserRoleAssignment> RoleAssignments => Set<UserRoleAssignment>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<PortalModule> Modules => Set<PortalModule>();
    public DbSet<PermissionDefinition> PermissionDefinitions => Set<PermissionDefinition>();
    public DbSet<Role> PortalRoles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRole> PortalUserRoles => Set<UserRole>();
    public DbSet<UserDataScope> UserDataScopes => Set<UserDataScope>();
    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<StoredFile> StoredFiles => Set<StoredFile>();
    public DbSet<Email.OutboxEmail> EmailOutbox => Set<Email.OutboxEmail>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.HasDefaultSchema(Schema);

        // Identity's default table names, without the AspNet prefix.
        b.Entity<AppUser>(e =>
        {
            e.ToTable("users");
            e.Property(u => u.DisplayName).HasMaxLength(200);
            e.Property(u => u.PreferredLanguage).HasMaxLength(16);
        });
        // Identity's own role tables are not used; portal roles are below. Renamed so they cannot be confused.
        b.Entity<IdentityRole<Guid>>().ToTable("identity_roles");
        b.Entity<IdentityUserRole<Guid>>().ToTable("identity_user_roles");
        b.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        b.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        b.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        b.Entity<IdentityRoleClaim<Guid>>().ToTable("identity_role_claims");

        b.Entity<Plant>(e =>
        {
            e.ToTable("plants");
            e.Property(p => p.Code).HasMaxLength(32);
            e.Property(p => p.Name).HasMaxLength(200);
            e.Property(p => p.TimeZone).HasMaxLength(64);
            e.HasIndex(p => p.Code).IsUnique();
            e.HasMany(p => p.Sections).WithOne(s => s.Plant).HasForeignKey(s => s.PlantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Section>(e =>
        {
            e.ToTable("sections");
            e.Property(s => s.Name).HasMaxLength(200);
            e.HasIndex(s => new { s.PlantId, s.Name }).IsUnique();
            e.HasMany(s => s.Lines).WithOne(l => l.Section).HasForeignKey(l => l.SectionId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Line>(e =>
        {
            e.ToTable("lines");
            e.Property(l => l.Code).HasMaxLength(32);
            e.Property(l => l.Name).HasMaxLength(200);
            e.HasIndex(l => new { l.SectionId, l.Name }).IsUnique();
        });

        b.Entity<UserRoleAssignment>(e =>
        {
            e.ToTable("user_role_assignments");
            e.Property(a => a.RoleKey).HasMaxLength(64);
            e.HasIndex(a => new { a.UserId, a.RoleKey, a.PlantId }).IsUnique().AreNullsDistinct(false);
            e.HasOne<AppUser>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Plant>().WithMany().HasForeignKey(a => a.PlantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AuditEntry>(e =>
        {
            e.ToTable("audit_log");
            e.Property(a => a.Id).UseIdentityAlwaysColumn();
            e.Property(a => a.UserName).HasMaxLength(256);
            e.Property(a => a.Action).HasMaxLength(100);
            e.Property(a => a.EntityType).HasMaxLength(100);
            e.Property(a => a.EntityId).HasMaxLength(100);
            // json, not jsonb: jsonb rewrites the text (key order, spacing), which would break the hash chain.
            e.Property(a => a.Details).HasColumnType("json");
            e.Property(a => a.IpAddress).HasMaxLength(64);
            e.Property(a => a.PreviousHash).HasMaxLength(64);
            e.Property(a => a.Hash).HasMaxLength(64);
            e.HasIndex(a => a.TimestampUtc);
            e.HasIndex(a => new { a.EntityType, a.EntityId });
            e.Property(a => a.ModuleKey).HasMaxLength(64);
            e.Property(a => a.UserAgent).HasMaxLength(512);
            e.Property(a => a.CorrelationId).HasMaxLength(64);
            e.HasIndex(a => a.ModuleKey);
        });

        b.Entity<PortalModule>(e =>
        {
            e.ToTable("modules");
            e.HasKey(m => m.Key);
            e.Property(m => m.Key).HasMaxLength(64);
            e.Property(m => m.DisplayName).HasMaxLength(100);
            e.Property(m => m.Description).HasMaxLength(500);
            e.Property(m => m.Icon).HasMaxLength(40);
            e.Property(m => m.Route).HasMaxLength(100);
        });

        b.Entity<PermissionDefinition>(e =>
        {
            e.ToTable("permissions");
            e.HasKey(p => p.Key);
            e.Property(p => p.Key).HasMaxLength(128);
            e.Property(p => p.ModuleKey).HasMaxLength(64);
            e.Property(p => p.Name).HasMaxLength(100);
            e.Property(p => p.Description).HasMaxLength(500);
            e.HasIndex(p => p.ModuleKey);
        });

        b.Entity<Role>(e =>
        {
            e.ToTable("roles");
            e.Property(r => r.Key).HasMaxLength(64);
            e.Property(r => r.Name).HasMaxLength(100);
            e.Property(r => r.Description).HasMaxLength(500);
            e.HasIndex(r => r.Key).IsUnique();
            e.HasMany(r => r.Permissions).WithOne().HasForeignKey(p => p.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RolePermission>(e =>
        {
            e.ToTable("role_permissions");
            e.HasKey(p => new { p.RoleId, p.PermissionKey });
            // No foreign key to permissions: a module's permissions are written at start-up, after migrations.
            e.Property(p => p.PermissionKey).HasMaxLength(128);
        });

        b.Entity<UserRole>(e =>
        {
            e.ToTable("user_roles");
            e.HasIndex(r => new { r.UserId, r.RoleId, r.PlantId }).IsUnique().AreNullsDistinct(false);
            e.HasOne(r => r.Role).WithMany().HasForeignKey(r => r.RoleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Plant>().WithMany().HasForeignKey(r => r.PlantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<UserDataScope>(e =>
        {
            e.ToTable("user_data_scopes");
            e.Property(s => s.ModuleKey).HasMaxLength(64);
            e.Property(s => s.ScopeType).HasMaxLength(64);
            e.Property(s => s.ScopeValue).HasMaxLength(128);
            e.HasIndex(s => new { s.UserId, s.ModuleKey, s.ScopeType, s.ScopeValue }).IsUnique();
            e.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<UserSession>(e =>
        {
            e.ToTable("sessions");
            e.Property(s => s.TokenHash).HasMaxLength(32);
            e.HasIndex(s => s.TokenHash).IsUnique();
            e.HasIndex(s => new { s.UserId, s.RevokedUtc });
            e.Property(s => s.RevokeReason).HasMaxLength(64);
            e.Property(s => s.IpAddress).HasMaxLength(64);
            e.Property(s => s.UserAgent).HasMaxLength(512);
            e.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<StoredFile>(e =>
        {
            e.ToTable("stored_files");
            e.Property(f => f.ModuleKey).HasMaxLength(64);
            e.Property(f => f.OriginalName).HasMaxLength(255);
            e.Property(f => f.StoredName).HasMaxLength(64);
            e.Property(f => f.ContentType).HasMaxLength(128);
            e.Property(f => f.Sha256).HasMaxLength(64);
            e.Property(f => f.ScanStatus).HasMaxLength(32);
            e.HasIndex(f => f.ModuleKey);
        });

        b.Entity<Email.OutboxEmail>(e =>
        {
            e.ToTable("email_outbox");
            e.Property(x => x.ModuleKey).HasMaxLength(64);
            e.Property(x => x.Kind).HasMaxLength(40);
            e.Property(x => x.RelatedId).HasMaxLength(64);
            e.Property(x => x.ToAddresses).HasMaxLength(2000);
            e.Property(x => x.Subject).HasMaxLength(300);
            e.Property(x => x.Status).HasMaxLength(12);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasIndex(x => new { x.Status, x.NextAttemptUtc });
            e.HasIndex(x => new { x.ModuleKey, x.PlantId, x.CreatedUtc });
        });
    }
}
