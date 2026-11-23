using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlantDigitalization.Modules.MachineMonitoring.Domain;

namespace PlantDigitalization.Modules.MachineMonitoring.Data;

/// <summary>The Machine Monitoring module's own schema. Other modules never write here.</summary>
public sealed class MonitoringDbContext(DbContextOptions<MonitoringDbContext> options) : DbContext(options)
{
    public const string Schema = "monitoring";

    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<MachineState> States => Set<MachineState>();
    public DbSet<MachineStatusEvent> StatusEvents => Set<MachineStatusEvent>();
    public DbSet<MachineHeartbeat> Heartbeats => Set<MachineHeartbeat>();
    public DbSet<MachineConnectivityEvent> ConnectivityEvents => Set<MachineConnectivityEvent>();
    public DbSet<UserMachineAssignment> MachineAssignments => Set<UserMachineAssignment>();
    public DbSet<FloorLayout> Layouts => Set<FloorLayout>();
    public DbSet<FloorLayoutCell> LayoutCells => Set<FloorLayoutCell>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);

        b.Entity<Machine>(e =>
        {
            e.ToTable("machines");
            e.Property(m => m.DisplayName).HasMaxLength(200);
            e.Property(m => m.HeartbeatTopic).HasMaxLength(256);
            e.HasIndex(m => new { m.PlantId, m.MachineNumber }).IsUnique();
            e.HasIndex(m => m.LineId);
            e.HasMany(m => m.Lamps).WithOne().HasForeignKey(l => l.MachineId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(m => m.Lamps).AutoInclude();
        });

        b.Entity<MachineLamp>(e =>
        {
            e.ToTable("machine_lamps", t =>
            {
                t.HasCheckConstraint("ck_machine_lamps_position", $"position BETWEEN 1 AND {MachineLamp.MaxPerMachine}");
                t.HasCheckConstraint("ck_machine_lamps_color", $"color IN ({string.Join(", ", LampColors.All.Select(c => $"'{c}'"))})");
                t.HasCheckConstraint("ck_machine_lamps_signal", $"signal IN ({string.Join(", ", LampSignals.All.Select(s => $"'{s}'"))})");
            });
            e.HasKey(l => new { l.MachineId, l.Position });
            e.Property(l => l.Color).HasMaxLength(16);
            e.Property(l => l.Signal).HasMaxLength(16);
            e.Property(l => l.Topic).HasMaxLength(256);
            // One lamp per signal on a machine; topics are kept unique across active machines by the admin service.
            e.HasIndex(l => new { l.MachineId, l.Signal }).IsUnique();
            e.HasIndex(l => l.Topic);
        });

        b.Entity<MachineState>(e =>
        {
            e.ToTable("machine_current_state");
            e.HasKey(s => s.MachineId);
            e.Ignore(s => s.LastSeenUtc);
            Lamp(e.OwnsOne(s => s.Red), "red");
            Lamp(e.OwnsOne(s => s.Yellow), "yellow");
            Lamp(e.OwnsOne(s => s.Green), "green");
            e.Property(s => s.Firmware).HasMaxLength(32);
            e.Property(s => s.IpAddress).HasMaxLength(64);
            e.Property(s => s.Status).HasMaxLength(16);
            e.HasOne<Machine>().WithOne().HasForeignKey<MachineState>(s => s.MachineId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MachineStatusEvent>(e =>
        {
            e.ToTable("machine_status_events");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.LightColor).HasMaxLength(8);
            e.HasIndex(x => new { x.MachineId, x.TimestampUtc });
            e.HasOne<Machine>().WithMany().HasForeignKey(x => x.MachineId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MachineHeartbeat>(e =>
        {
            e.ToTable("machine_heartbeats");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.Firmware).HasMaxLength(32);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.HasIndex(x => new { x.MachineId, x.TimestampUtc });
            e.HasIndex(x => x.TimestampUtc);
            e.HasOne<Machine>().WithMany().HasForeignKey(x => x.MachineId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MachineConnectivityEvent>(e =>
        {
            e.ToTable("machine_connectivity_events");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.HasIndex(x => new { x.MachineId, x.TimestampUtc });
            e.HasOne<Machine>().WithMany().HasForeignKey(x => x.MachineId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<UserMachineAssignment>(e =>
        {
            e.ToTable("user_machine_assignments");
            e.HasKey(x => new { x.UserId, x.MachineId });
            e.HasIndex(x => x.MachineId);
            e.HasOne<Machine>().WithMany().HasForeignKey(x => x.MachineId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<FloorLayout>(e =>
        {
            e.ToTable("floor_layouts");
            e.Property(l => l.Name).HasMaxLength(100);
            e.Property(l => l.Version).IsRowVersion();
            e.HasIndex(l => new { l.PlantId, l.Name }).IsUnique();
            e.HasMany(l => l.Cells).WithOne().HasForeignKey(c => c.LayoutId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<FloorLayoutCell>(e =>
        {
            e.ToTable("floor_layout_cells");
            e.HasKey(c => new { c.LayoutId, c.Row, c.Column });
            e.Property(c => c.Label).HasMaxLength(60);
            e.HasOne<Machine>().WithMany().HasForeignKey(c => c.MachineId).OnDelete(DeleteBehavior.SetNull);
            // A machine stands in one place: on one board, in one cell.
            e.HasIndex(c => c.MachineId).IsUnique().HasFilter("machine_id IS NOT NULL");
        });
    }

    private static void Lamp(OwnedNavigationBuilder<MachineState, LampState> o, string prefix)
    {
        o.Property(l => l.IsOn).HasColumnName($"{prefix}_is_on");
        o.Property(l => l.IsBlinking).HasColumnName($"{prefix}_is_blinking");
        o.Property(l => l.IsOfflineCached).HasColumnName($"{prefix}_is_offline_cached");
        o.Property(l => l.LastToggleUtc).HasColumnName($"{prefix}_last_toggle_utc");
        o.Property(l => l.LastMessageUtc).HasColumnName($"{prefix}_last_message_utc");
        o.Property(l => l.RecentToggleCount).HasColumnName($"{prefix}_recent_toggle_count");
    }
}
