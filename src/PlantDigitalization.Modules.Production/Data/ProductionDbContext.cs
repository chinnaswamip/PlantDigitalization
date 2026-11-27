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
    public DbSet<CheckSheetTemplate> CheckTemplates => Set<CheckSheetTemplate>();
    public DbSet<CheckItem> CheckItems => Set<CheckItem>();
    public DbSet<CheckEntry> CheckEntries => Set<CheckEntry>();
    public DbSet<CheckResult> CheckResults => Set<CheckResult>();
    public DbSet<MachineComponent> Components => Set<MachineComponent>();
    public DbSet<RejectReason> RejectReasons => Set<RejectReason>();
    public DbSet<RejectionEntry> Rejections => Set<RejectionEntry>();
    public DbSet<OperatorShift> OperatorShifts => Set<OperatorShift>();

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
            e.Property(r => r.LocalName).HasMaxLength(120);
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
            e.HasIndex(x => x.RejectionId).IsUnique().HasFilter("rejection_id IS NOT NULL");
            e.HasOne<RejectionEntry>().WithMany().HasForeignKey(x => x.RejectionId).OnDelete(DeleteBehavior.Cascade);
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

        b.Entity<CheckSheetTemplate>(e =>
        {
            e.ToTable("check_templates", t => t.HasCheckConstraint("ck_check_templates_frequency", "frequency IN ('shift', 'interval')"));
            e.Property(x => x.Code).HasMaxLength(24);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.LocalName).HasMaxLength(160);
            e.Property(x => x.Description).HasMaxLength(400);
            e.Property(x => x.Frequency).HasMaxLength(16);
            e.HasIndex(x => new { x.PlantId, x.Code }).IsUnique();
            e.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.TemplateId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CheckItem>(e =>
        {
            e.ToTable("check_items", t => t.HasCheckConstraint("ck_check_items_kind", "kind IN ('ok', 'number')"));
            e.Property(x => x.Text).HasMaxLength(200);
            e.Property(x => x.LocalText).HasMaxLength(300);
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.Method).HasMaxLength(80);
            e.Property(x => x.Unit).HasMaxLength(16);
        });

        b.Entity<CheckEntry>(e =>
        {
            e.ToTable("check_entries");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.SlotKey).HasMaxLength(32);
            e.Property(x => x.ShiftCode).HasMaxLength(8);
            e.Property(x => x.SubmittedByName).HasMaxLength(200);
            e.Property(x => x.OrderNumber).HasMaxLength(20);
            e.Property(x => x.Remarks).HasMaxLength(500);
            // A slot is filled once.
            e.HasIndex(x => new { x.TemplateId, x.MachineId, x.SlotKey }).IsUnique();
            e.HasIndex(x => new { x.PlantId, x.ShiftDate });
            e.HasOne<CheckSheetTemplate>().WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Results).WithOne().HasForeignKey(r => r.EntryId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CheckResult>(e =>
        {
            e.ToTable("check_results");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.HasIndex(x => x.ItemId);
            e.HasOne<CheckItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<MachineComponent>(e =>
        {
            e.ToTable("machine_components", t => t.HasCheckConstraint("ck_machine_components_cycle", "cycle_seconds > 0"));
            e.HasKey(x => new { x.MachineId, x.Material });
            e.Property(x => x.Material).HasMaxLength(40);
            e.Property(x => x.Description).HasMaxLength(120);
            e.Property(x => x.UpdatedBy).HasMaxLength(200);
        });

        b.Entity<RejectReason>(e =>
        {
            e.ToTable("reject_reasons");
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(16);
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.LocalName).HasMaxLength(120);
            e.Property(x => x.Category).HasMaxLength(60);
        });

        b.Entity<RejectionEntry>(e =>
        {
            e.ToTable("rejections", t =>
            {
                t.HasCheckConstraint("ck_rejections_quantity", "quantity > 0");
                t.HasCheckConstraint("ck_rejections_disposition", "disposition IN ('scrap', 'rework')");
            });
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.OrderNumber).HasMaxLength(20);
            e.Property(x => x.Material).HasMaxLength(40);
            e.Property(x => x.ShiftCode).HasMaxLength(8);
            e.Property(x => x.ReasonCode).HasMaxLength(16);
            e.Property(x => x.Disposition).HasMaxLength(16);
            e.Property(x => x.Remarks).HasMaxLength(300);
            e.Property(x => x.EnteredByName).HasMaxLength(200);
            e.HasIndex(x => new { x.PlantId, x.ShiftDate });
            e.HasIndex(x => new { x.MachineId, x.AttributedUtc });
            e.HasOne<RejectReason>().WithMany().HasForeignKey(x => x.ReasonCode).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<OperatorShift>(e =>
        {
            e.ToTable("operator_shifts");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.ShiftCode).HasMaxLength(8);
            e.Property(x => x.OperatorName).HasMaxLength(200);
            e.HasIndex(x => new { x.PlantId, x.ShiftDate });
            e.HasIndex(x => new { x.MachineId, x.SignedOnUtc });
        });
    }
}
