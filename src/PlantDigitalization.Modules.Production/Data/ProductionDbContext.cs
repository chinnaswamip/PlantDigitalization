using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.Production.Domain;

namespace PlantDigitalization.Modules.Production.Data;

/// <summary>The Production module's own schema. Machines and their lamp history stay in the monitoring schema.</summary>
public sealed class ProductionDbContext(DbContextOptions<ProductionDbContext> options) : DbContext(options)
{
    public const string Schema = "production";

    public DbSet<MachineProfile> Profiles => Set<MachineProfile>();
    public DbSet<ShiftDefinition> Shifts => Set<ShiftDefinition>();
    public DbSet<DowntimeReason> Reasons => Set<DowntimeReason>();
    public DbSet<DowntimeEntry> DowntimeEntries => Set<DowntimeEntry>();
    public DbSet<ProductionCount> Counts => Set<ProductionCount>();
    public DbSet<ProductionOrder> Orders => Set<ProductionOrder>();
    public DbSet<SapConfirmation> Confirmations => Set<SapConfirmation>();
    public DbSet<IntegrationRun> IntegrationRuns => Set<IntegrationRun>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);

        b.Entity<MachineProfile>(e =>
        {
            e.ToTable("machine_profiles", t => t.HasCheckConstraint("ck_machine_profiles_kind", "kind IN ('cnc', 'conventional')"));
            e.HasKey(p => p.MachineId);
            e.Property(p => p.Kind).HasMaxLength(16);
            e.Property(p => p.Process).HasMaxLength(80);
            e.Property(p => p.Model).HasMaxLength(120);
            e.Property(p => p.SignalSource).HasMaxLength(120);
            e.Property(p => p.WorkCenter).HasMaxLength(16);
            e.HasIndex(p => p.WorkCenter);
        });

        b.Entity<ShiftDefinition>(e =>
        {
            e.ToTable("shifts");
            e.Property(s => s.Code).HasMaxLength(8);
            e.Property(s => s.Name).HasMaxLength(60);
            e.HasIndex(s => new { s.PlantId, s.Code }).IsUnique();
        });

        b.Entity<DowntimeReason>(e =>
        {
            e.ToTable("downtime_reasons");
            e.HasKey(r => r.Code);
            e.Property(r => r.Code).HasMaxLength(16);
            e.Property(r => r.Name).HasMaxLength(80);
            e.Property(r => r.Category).HasMaxLength(60);
            e.Property(r => r.Color).HasMaxLength(16);
        });

        b.Entity<DowntimeEntry>(e =>
        {
            e.ToTable("downtime_entries");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.ReasonCode).HasMaxLength(16);
            e.Property(x => x.Comment).HasMaxLength(300);
            e.Property(x => x.EnteredByName).HasMaxLength(200);
            // One reason per stop.
            e.HasIndex(x => new { x.MachineId, x.StopStartUtc }).IsUnique();
            e.HasOne<DowntimeReason>().WithMany().HasForeignKey(x => x.ReasonCode).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ProductionCount>(e =>
        {
            e.ToTable("production_counts");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.HasIndex(x => new { x.MachineId, x.TimestampUtc });
        });

        b.Entity<ProductionOrder>(e =>
        {
            e.ToTable("production_orders");
            e.HasKey(o => o.OrderNumber);
            e.Property(o => o.OrderNumber).HasMaxLength(20);
            e.Property(o => o.Operation).HasMaxLength(8);
            e.Property(o => o.Material).HasMaxLength(40);
            e.Property(o => o.MaterialDescription).HasMaxLength(120);
            e.Property(o => o.WorkCenter).HasMaxLength(16);
            e.Property(o => o.Unit).HasMaxLength(8);
            e.Property(o => o.Status).HasMaxLength(16);
            e.HasIndex(o => new { o.PlantId, o.Status });
            e.HasIndex(o => new { o.MachineId, o.ActualStartUtc });
        });

        b.Entity<SapConfirmation>(e =>
        {
            e.ToTable("sap_confirmations");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.OrderNumber).HasMaxLength(20);
            e.Property(x => x.Operation).HasMaxLength(8);
            e.Property(x => x.WorkCenter).HasMaxLength(16);
            e.Property(x => x.Status).HasMaxLength(16);
            e.Property(x => x.SapReference).HasMaxLength(40);
            e.Property(x => x.Message).HasMaxLength(500);
            // A shift's output on an order is confirmed once.
            e.HasIndex(x => new { x.OrderNumber, x.MachineId, x.FromUtc }).IsUnique();
            e.HasIndex(x => x.Status);
        });

        b.Entity<IntegrationRun>(e =>
        {
            e.ToTable("integration_runs");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.Kind).HasMaxLength(32);
            e.Property(x => x.Trigger).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(16);
            e.Property(x => x.Message).HasMaxLength(1000);
            e.HasIndex(x => x.StartedUtc);
        });
    }
}
