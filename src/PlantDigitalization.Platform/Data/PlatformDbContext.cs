using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Platform.Access;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Identity;
using PlantDigitalization.Platform.Organisation;

namespace PlantDigitalization.Platform.Data;

/// <summary>Core schema shared by every module: identity, organisation, access and audit.</summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public const string Schema = "platform";

    public DbSet<Plant> Plants => Set<Plant>();
    public DbSet<Section> Sections => Set<Section>();
    public DbSet<Line> Lines => Set<Line>();
    public DbSet<UserRoleAssignment> RoleAssignments => Set<UserRoleAssignment>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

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
        });
    }
}
