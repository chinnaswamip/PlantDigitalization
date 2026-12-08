using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.CheckSheets.Domain;

namespace PlantDigitalization.Modules.CheckSheets.Data;

/// <summary>
/// The module's own tables, in schema "checksheets". New migrations:
/// <code>
/// dotnet ef migrations add &lt;Name&gt; --project src/PlantDigitalization.Modules.CheckSheets --startup-project src/PlantDigitalization.Api --context CheckSheetsDbContext --output-dir Data/Migrations
/// </code>
/// The model is described in docs/modules/checksheets.md (§ Database design).
/// </summary>
public sealed class CheckSheetsDbContext(DbContextOptions<CheckSheetsDbContext> options) : DbContext(options)
{
    public const string Schema = CheckSheetsModule.Key;
    public const string RecordNoSequence = "record_no_seq";

    // masters
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Template> Templates => Set<Template>();
    public DbSet<TemplateVersion> TemplateVersions => Set<TemplateVersion>();
    public DbSet<TemplateField> TemplateFields => Set<TemplateField>();
    public DbSet<TemplateSpec> TemplateSpecs => Set<TemplateSpec>();
    public DbSet<TemplateSection> TemplateSections => Set<TemplateSection>();
    public DbSet<TemplatePoint> TemplatePoints => Set<TemplatePoint>();
    public DbSet<TemplateNote> TemplateNotes => Set<TemplateNote>();
    public DbSet<TemplateSignoffRole> TemplateSignoffRoles => Set<TemplateSignoffRole>();
    public DbSet<Reason> Reasons => Set<Reason>();
    public DbSet<WasteCategory> WasteCategories => Set<WasteCategory>();
    public DbSet<BreakdownCategory> BreakdownCategories => Set<BreakdownCategory>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<DepartmentTemplate> DepartmentTemplates => Set<DepartmentTemplate>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<UserTemplate> UserTemplates => Set<UserTemplate>();
    public DbSet<NotificationSettings> NotificationSettings => Set<NotificationSettings>();

    // transactions
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<SubmissionResponse> Responses => Set<SubmissionResponse>();
    public DbSet<SubmissionReading> Readings => Set<SubmissionReading>();
    public DbSet<SubmissionPhoto> Photos => Set<SubmissionPhoto>();
    public DbSet<SubmissionHistory> History => Set<SubmissionHistory>();
    public DbSet<SliderDetail> SliderDetails => Set<SliderDetail>();
    public DbSet<BreakdownDetail> BreakdownDetails => Set<BreakdownDetail>();
    public DbSet<BreakdownProblem> BreakdownProblems => Set<BreakdownProblem>();
    public DbSet<WasteQuantity> WasteQuantities => Set<WasteQuantity>();
    public DbSet<SubmissionFieldValue> FieldValues => Set<SubmissionFieldValue>();
    public DbSet<MonthlySignoff> Signoffs => Set<MonthlySignoff>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);
        b.HasSequence<long>(RecordNoSequence).StartsAt(1).IncrementsBy(1);

        // ------------------------------------------------------------------ global masters
        b.Entity<Category>(e =>
        {
            e.ToTable("categories");
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(32);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Icon).HasMaxLength(40);
        });

        b.Entity<Template>(e =>
        {
            e.ToTable("templates");
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.CategoryCode).HasMaxLength(32);
            e.Property(x => x.FormKind).HasMaxLength(16);
            e.HasIndex(x => x.Key).IsUnique();
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryCode).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Versions).WithOne(x => x.Template).HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TemplateVersion>(e =>
        {
            e.ToTable("template_versions");
            e.Property(x => x.Status).HasMaxLength(12);
            e.Property(x => x.DocCode).HasMaxLength(40);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.PrintedDepartment).HasMaxLength(100);
            e.Property(x => x.DefaultItem).HasMaxLength(40);
            e.Property(x => x.DefaultMachine).HasMaxLength(60);
            e.Property(x => x.SymbolMode).HasMaxLength(8);
            e.Property(x => x.CheckedByLabel).HasMaxLength(60);
            e.Property(x => x.PrintLayout).HasMaxLength(40);
            e.Property(x => x.ChangeNote).HasMaxLength(1000);
            e.HasIndex(x => new { x.TemplateId, x.VersionNo }).IsUnique();
            // at most one published version per form
            e.HasIndex(x => x.TemplateId).IsUnique().HasFilter("status = 'published'").HasDatabaseName("ux_template_versions_published");
            e.HasIndex(x => x.DocCode);
            e.HasOne(x => x.Spec).WithOne().HasForeignKey<TemplateSpec>(x => x.TemplateVersionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Sections).WithOne().HasForeignKey(x => x.TemplateVersionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Fields).WithOne().HasForeignKey(x => x.TemplateVersionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Notes).WithOne().HasForeignKey(x => x.TemplateVersionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.SignoffRoles).WithOne().HasForeignKey(x => x.TemplateVersionId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TemplateField>(e =>
        {
            e.ToTable("template_fields");
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.Label).HasMaxLength(100);
            e.Property(x => x.FieldType).HasMaxLength(12);
            e.Property(x => x.Unit).HasMaxLength(20);
            e.Property(x => x.MinValue).HasPrecision(14, 4);
            e.Property(x => x.MaxValue).HasPrecision(14, 4);
            e.Property(x => x.Placement).HasMaxLength(8);
            e.HasIndex(x => new { x.TemplateVersionId, x.Key }).IsUnique();
        });

        b.Entity<TemplateSpec>(e =>
        {
            e.ToTable("template_specs");
            e.HasKey(x => x.TemplateVersionId);
            e.Property(x => x.Label).HasMaxLength(100);
            e.Property(x => x.Unit).HasMaxLength(16);
            foreach (var p in new[] { nameof(TemplateSpec.Nominal), nameof(TemplateSpec.PlusTolerance), nameof(TemplateSpec.MinusTolerance),
                         nameof(TemplateSpec.ScaleMin), nameof(TemplateSpec.ScaleMax), nameof(TemplateSpec.Step) })
                e.Property(p).HasPrecision(9, 4);
            e.Ignore(x => x.Min);
            e.Ignore(x => x.Max);
        });

        b.Entity<TemplateSection>(e =>
        {
            e.ToTable("template_sections");
            e.Property(x => x.Key).HasMaxLength(16);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.RoleLabel).HasMaxLength(60);
            e.HasIndex(x => new { x.TemplateVersionId, x.Key }).IsUnique();
            e.HasMany(x => x.Points).WithOne().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TemplatePoint>(e =>
        {
            e.ToTable("template_points");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.LocalName).HasMaxLength(200);
            e.Property(x => x.Frequency).HasMaxLength(10);
            e.Property(x => x.InputType).HasMaxLength(10);
            e.Property(x => x.Unit).HasMaxLength(20);
            e.Property(x => x.MinValue).HasPrecision(12, 4);
            e.Property(x => x.MaxValue).HasPrecision(12, 4);
            e.HasIndex(x => new { x.SectionId, x.SortOrder });
        });

        b.Entity<TemplateNote>(e => { e.ToTable("template_notes"); e.Property(x => x.Text).HasMaxLength(500); });
        b.Entity<TemplateSignoffRole>(e => { e.ToTable("template_signoff_roles"); e.Property(x => x.RoleLabel).HasMaxLength(60); });

        b.Entity<Reason>(e =>
        {
            e.ToTable("reasons");
            e.Property(x => x.Kind).HasMaxLength(8);
            e.Property(x => x.Text).HasMaxLength(200);
            e.HasIndex(x => new { x.Kind, x.Text }).IsUnique();
        });

        b.Entity<WasteCategory>(e =>
        {
            e.ToTable("waste_categories");
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.SubLabel).HasMaxLength(100);
            e.Property(x => x.Responsibility).HasMaxLength(20);
            e.HasIndex(x => x.Number).IsUnique();
        });

        b.Entity<BreakdownCategory>(e =>
        {
            e.ToTable("breakdown_categories");
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(4);
            e.Property(x => x.Label).HasMaxLength(40);
        });

        // ------------------------------------------------------------------ plant masters
        b.Entity<Department>(e =>
        {
            e.ToTable("departments");
            e.Property(x => x.Code).HasMaxLength(16);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.EngineerName).HasMaxLength(100);
            e.HasIndex(x => new { x.PlantId, x.Code }).IsUnique();
            e.HasMany(x => x.Templates).WithOne().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DepartmentTemplate>(e =>
        {
            e.ToTable("department_templates");
            e.HasKey(x => new { x.DepartmentId, x.TemplateId });
            e.HasOne<Template>().WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Shift>(e =>
        {
            e.ToTable("shifts");
            e.Property(x => x.Code).HasMaxLength(4);
            e.Property(x => x.Symbol).HasMaxLength(4);
            e.HasIndex(x => new { x.PlantId, x.Code }).IsUnique();
        });

        b.Entity<Machine>(e =>
        {
            e.ToTable("machines");
            e.Property(x => x.Code).HasMaxLength(60);
            e.Property(x => x.MachineType).HasMaxLength(40);
            e.Property(x => x.SerialNo).HasMaxLength(20);
            e.Property(x => x.Kind).HasMaxLength(40);
            e.HasIndex(x => new { x.PlantId, x.Code }).IsUnique();
        });

        b.Entity<Item>(e =>
        {
            e.ToTable("items");
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => new { x.PlantId, x.Code }).IsUnique();
        });

        b.Entity<UserProfile>(e =>
        {
            e.ToTable("user_profiles");
            e.HasKey(x => x.UserId);
            e.Property(x => x.EmployeeId).HasMaxLength(20);
            e.Property(x => x.Designation).HasMaxLength(60);
            e.Property(x => x.ShiftCode).HasMaxLength(4);
            e.Property(x => x.EngineerName).HasMaxLength(100);
            e.HasIndex(x => new { x.PlantId, x.EmployeeId }).IsUnique();
            e.HasIndex(x => x.ApproverUserId);
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Templates).WithOne().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<UserTemplate>(e =>
        {
            e.ToTable("user_templates");
            e.HasKey(x => new { x.UserId, x.TemplateId });
            e.HasOne<Template>().WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Cascade);
        });

        // ------------------------------------------------------------------ transactions
        b.Entity<Submission>(e =>
        {
            e.ToTable("submissions");
            e.Property(x => x.RecordNo).HasDefaultValueSql($"nextval('{Schema}.{RecordNoSequence}')");
            e.Property(x => x.FormKind).HasMaxLength(16);
            e.Property(x => x.ShiftCode).HasMaxLength(4);
            e.Property(x => x.ItemCode).HasMaxLength(40);
            e.Property(x => x.MachineText).HasMaxLength(60);
            e.Property(x => x.MachineNo).HasMaxLength(20);
            foreach (var p in new[] { nameof(Submission.CheckedBy), nameof(Submission.EngineerName), nameof(Submission.E1Sign),
                         nameof(Submission.LineIncharge), nameof(Submission.SubmittedByName), nameof(Submission.ApproverName), nameof(Submission.DecidedByName) })
                e.Property(p).HasMaxLength(100);
            e.Property(x => x.Production).HasPrecision(12, 3);
            e.Property(x => x.Remarks).HasMaxLength(2000);
            e.Property(x => x.Status).HasMaxLength(12);
            e.Property(x => x.DecisionRemark).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => x.RecordNo).IsUnique();
            e.HasIndex(x => new { x.PlantId, x.TemplateId, x.EntryDate });
            e.HasIndex(x => new { x.PlantId, x.EntryDate });
            e.HasIndex(x => new { x.ApproverUserId, x.Status });
            e.HasIndex(x => new { x.CreatedBy, x.Status });
            e.HasOne<Template>().WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TemplateVersion>().WithMany().HasForeignKey(x => x.TemplateVersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Machine>().WithMany().HasForeignKey(x => x.MachineId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Responses).WithOne().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Readings).WithOne().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Photos).WithOne().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.History).WithOne().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.WasteQuantities).WithOne().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.FieldValues).WithOne().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Slider).WithOne().HasForeignKey<SliderDetail>(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Breakdown).WithOne().HasForeignKey<BreakdownDetail>(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SubmissionResponse>(e =>
        {
            e.ToTable("submission_responses");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.SectionKey).HasMaxLength(16);
            e.Property(x => x.SectionTitle).HasMaxLength(200);
            e.Property(x => x.PointName).HasMaxLength(200);
            e.Property(x => x.Frequency).HasMaxLength(10);
            e.Property(x => x.InputType).HasMaxLength(10);
            e.Property(x => x.Role).HasMaxLength(4);
            e.Property(x => x.Result).HasMaxLength(4);
            e.Property(x => x.Value).HasMaxLength(40);
            e.Property(x => x.Remark).HasMaxLength(250);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.Property(x => x.ReasonDetail).HasMaxLength(250);
            e.HasIndex(x => x.SubmissionId);
            e.HasIndex(x => x.Result);
        });

        b.Entity<SubmissionReading>(e =>
        {
            e.ToTable("submission_readings");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.Value).HasPrecision(9, 4);
            e.Property(x => x.Status).HasMaxLength(8);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.Property(x => x.Remark).HasMaxLength(500);
            e.HasIndex(x => x.SubmissionId);
        });

        b.Entity<SubmissionPhoto>(e => { e.ToTable("submission_photos"); e.Property(x => x.FileName).HasMaxLength(255); e.HasIndex(x => x.SubmissionId); });

        b.Entity<SubmissionHistory>(e =>
        {
            e.ToTable("submission_history");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.Action).HasMaxLength(16);
            e.Property(x => x.ByName).HasMaxLength(100);
            e.Property(x => x.Remark).HasMaxLength(1000);
            e.HasIndex(x => x.SubmissionId);
        });

        b.Entity<SliderDetail>(e =>
        {
            e.ToTable("slider_details");
            e.HasKey(x => x.SubmissionId);
            e.Property(x => x.SliderFrom).HasMaxLength(100);
            e.Property(x => x.SliderTo).HasMaxLength(100);
            e.Property(x => x.OperatorName).HasMaxLength(100);
            e.Property(x => x.LineInchargeName).HasMaxLength(100);
            e.Property(x => x.SignName).HasMaxLength(100);
        });

        b.Entity<BreakdownDetail>(e =>
        {
            e.ToTable("breakdown_details");
            e.HasKey(x => x.SubmissionId);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.BreakdownType).HasMaxLength(8);
            e.Property(x => x.SpareParts).HasMaxLength(300);
            e.Property(x => x.CorrectiveAction).HasMaxLength(1000);
            e.Property(x => x.LogRemarks).HasMaxLength(300);
            e.Property(x => x.DoneBy).HasMaxLength(100);
            e.Property(x => x.VerifiedBy).HasMaxLength(100);
            e.Property(x => x.Loto).HasMaxLength(20);
            e.Property(x => x.QualityAfterRepair).HasMaxLength(40);
            e.HasMany(x => x.Problems).WithOne().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<BreakdownProblem>(e =>
        {
            e.ToTable("breakdown_problems");
            e.HasKey(x => new { x.SubmissionId, x.CategoryCode });
            e.Property(x => x.CategoryCode).HasMaxLength(4);
            e.HasOne<BreakdownCategory>().WithMany().HasForeignKey(x => x.CategoryCode).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<WasteQuantity>(e =>
        {
            e.ToTable("waste_quantities");
            e.HasKey(x => new { x.SubmissionId, x.WasteCategoryId });
            e.Property(x => x.Quantity).HasPrecision(12, 3);
            e.HasOne<WasteCategory>().WithMany().HasForeignKey(x => x.WasteCategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SubmissionFieldValue>(e =>
        {
            e.ToTable("submission_field_values");
            e.HasKey(x => new { x.SubmissionId, x.FieldId });
            e.Property(x => x.FieldKey).HasMaxLength(40);
            e.Property(x => x.Label).HasMaxLength(100);
            e.Property(x => x.Value).HasMaxLength(500);
            e.Property(x => x.NumberValue).HasPrecision(14, 4);
            e.HasIndex(x => x.FieldKey);
        });

        b.Entity<NotificationSettings>(e =>
        {
            e.ToTable("notification_settings");
            e.HasKey(x => x.PlantId);
        });

        b.Entity<MonthlySignoff>(e =>
        {
            e.ToTable("monthly_signoffs");
            e.Property(x => x.Subject).HasMaxLength(100);
            e.Property(x => x.RoleLabel).HasMaxLength(60);
            e.Property(x => x.SignerName).HasMaxLength(100);
            e.HasIndex(x => new { x.PlantId, x.TemplateId, x.Month, x.Subject, x.RoleLabel }).IsUnique();
            e.HasOne<Template>().WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
