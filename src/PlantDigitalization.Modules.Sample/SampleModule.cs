using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.Sample;

// ============================================================================================ manifest

/// <summary>
/// "Sample Requests": a deliberately small module that shows every rule a real module follows. Records belong
/// to a plant and optionally a line, are created by a user, go through an approval nobody can do on their own
/// submission, and may carry one checked attachment. Copy it to start a new module.
/// </summary>
public sealed class SampleModule : IPortalModule
{
    public const string Key = "sample";

    public static class P
    {
        public const string View = "sample.requests.view";
        public const string Create = "sample.requests.create";
        public const string Approve = "sample.requests.approve";
    }

    public ModuleInfo Info { get; } = new(Key, "Sample Requests", "Reference module: requests with approval and attachments", "clipboard", 90);

    public IReadOnlyList<PermissionInfo> Permissions { get; } = new[]
    {
        new PermissionInfo(P.View, "View requests", "See requests in scope"),
        new PermissionInfo(P.Create, "Create requests", "Create, edit and submit own requests, attach a file"),
        new PermissionInfo(P.Approve, "Approve requests", "Approve or reject other people's submitted requests"),
    };

    public IReadOnlyList<string> ScopeTypes { get; } =
        new[] { Platform.Contracts.ScopeTypes.Plant, Platform.Contracts.ScopeTypes.Line, Platform.Contracts.ScopeTypes.Own };

    public void AddServices(IServiceCollection services, IConfiguration config) =>
        services.AddDbContext<SampleDbContext>((sp, o) => sp.GetRequiredService<IModuleDatabase>().Configure(o, SampleDbContext.Schema));

    public void MapEndpoints(RouteGroupBuilder api) => SampleEndpoints.Map(api);

    public async Task InitialiseAsync(IServiceProvider services, bool migrate, CancellationToken ct)
    {
        if (migrate) await services.GetRequiredService<SampleDbContext>().Database.MigrateAsync(ct);
    }
}

// ============================================================================================ data

public static class RequestStatus
{
    public const string Draft = "draft";
    public const string Submitted = "submitted";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
}

public sealed class SampleRequest : IPlantOwned, ILineOwned, IOwnedByUser
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PlantId { get; set; }
    public Guid? LineId { get; set; }
    public string Title { get; set; } = "";
    public string Details { get; set; } = "";
    public string Status { get; set; } = RequestStatus.Draft;
    public Guid CreatedBy { get; set; }
    public string CreatedByName { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public Guid? AttachmentId { get; set; }
    public string? AttachmentName { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedUtc { get; set; }
    public string? DecisionNote { get; set; }
    public uint Version { get; set; }
}

public sealed class SampleDbContext(DbContextOptions<SampleDbContext> options) : DbContext(options)
{
    public const string Schema = SampleModule.Key;

    public DbSet<SampleRequest> Requests => Set<SampleRequest>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);
        b.Entity<SampleRequest>(e =>
        {
            e.ToTable("requests");
            e.Property(r => r.Title).HasMaxLength(200);
            e.Property(r => r.Details).HasMaxLength(4000);
            e.Property(r => r.Status).HasMaxLength(16);
            e.Property(r => r.CreatedByName).HasMaxLength(256);
            e.Property(r => r.AttachmentName).HasMaxLength(255);
            e.Property(r => r.DecisionNote).HasMaxLength(1000);
            e.Property(r => r.Version).IsRowVersion();
            e.HasIndex(r => new { r.PlantId, r.Status });
            e.HasIndex(r => r.CreatedBy);
        });
    }
}

// ============================================================================================ API

public sealed record RequestInput(
    Guid PlantId,
    Guid? LineId,
    [property: Required, StringLength(200, MinimumLength = 3)] string Title,
    [property: StringLength(4000)] string? Details);

public sealed record DecisionInput(bool Approve, [property: StringLength(1000)] string? Note);

public static class SampleEndpoints
{
    private static readonly string[] Pending = { RequestStatus.Submitted };
    private static readonly UploadPolicy AttachmentPolicy =
        UploadPolicy.Of(5 * 1024 * 1024, UploadKind.Pdf, UploadKind.Png, UploadKind.Jpeg, UploadKind.Xlsx, UploadKind.Csv);

    private static object Dto(SampleRequest r) => new
    {
        r.Id, r.PlantId, r.LineId, r.Title, r.Details, r.Status, r.CreatedBy, r.CreatedByName, r.CreatedUtc, r.UpdatedUtc,
        r.AttachmentId, r.AttachmentName, r.DecidedBy, r.DecidedUtc, r.DecisionNote,
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/requests");

        g.MapGet("", async (string? status, ICurrentAccess current, SampleDbContext db, HttpContext http) =>
        {
            var scope = (await current.GetAsync(http.RequestAborted)).ScopeFor(SampleModule.P.View);
            var q = scope.Apply(db.Requests.AsNoTracking());
            if (!string.IsNullOrEmpty(status)) q = q.Where(r => r.Status == status);
            var rows = await q.OrderByDescending(r => r.UpdatedUtc).Take(500).ToListAsync(http.RequestAborted);
            return Results.Ok(rows.Select(Dto));
        }).RequirePermission(SampleModule.P.View);

        g.MapGet("/summary", async (ICurrentAccess current, SampleDbContext db, HttpContext http) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            var q = profile.ScopeFor(SampleModule.P.View).Apply(db.Requests.AsNoTracking());
            var counts = await q.GroupBy(r => r.Status).Select(x => new { Status = x.Key, Count = x.Count() }).ToListAsync(http.RequestAborted);
            var awaitingMe = profile.Has(SampleModule.P.Approve)
                ? await profile.ScopeFor(SampleModule.P.Approve).Apply(db.Requests.AsNoTracking())
                    .CountAsync(r => r.Status == RequestStatus.Submitted && r.CreatedBy != profile.UserId, http.RequestAborted)
                : 0;
            return Results.Ok(new { Counts = counts, AwaitingMyDecision = awaitingMe });
        }).RequirePermission(SampleModule.P.View);

        g.MapGet("/{id:guid}", async (Guid id, ICurrentAccess current, SampleDbContext db, HttpContext http) =>
        {
            var scope = (await current.GetAsync(http.RequestAborted)).ScopeFor(SampleModule.P.View);
            var r = await scope.Apply(db.Requests.AsNoTracking()).FirstOrDefaultAsync(x => x.Id == id, http.RequestAborted);
            return r is null ? ModuleResults.NotFound() : Results.Ok(Dto(r));
        }).RequirePermission(SampleModule.P.View);

        g.MapPost("", async (RequestInput input, ICurrentAccess current, SampleDbContext db, IAuditWriter audit, TimeProvider clock, HttpContext http) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            var now = clock.GetUtcNow().UtcDateTime;
            var r = new SampleRequest
            {
                PlantId = input.PlantId, LineId = input.LineId, Title = input.Title.Trim(), Details = input.Details?.Trim() ?? "",
                CreatedBy = profile.UserId, CreatedByName = profile.UserName, CreatedUtc = now, UpdatedUtc = now,
            };
            // The new record must itself be inside what the user may create (plant, line, own).
            if (!profile.ScopeFor(SampleModule.P.Create).Allows(r))
                return Results.Problem(statusCode: 403, title: "You cannot create requests for this plant or line.");
            db.Requests.Add(r);
            await db.SaveChangesAsync(http.RequestAborted);
            await audit.WriteAsync(SampleModule.Key, "sample.request.created", "request", r.Id.ToString(), r.PlantId, new { r.Title, r.LineId }, http.RequestAborted);
            return Results.Ok(Dto(r));
        }).RequirePermission(SampleModule.P.Create);

        g.MapPut("/{id:guid}", async (Guid id, RequestInput input, ICurrentAccess current, SampleDbContext db, IAuditWriter audit, TimeProvider clock, HttpContext http) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            var r = await OwnDraftAsync(id, profile, db, http);
            if (r is null) return ModuleResults.NotFound();
            if (input.PlantId != r.PlantId) return ModuleResults.Invalid("plantId", "A request cannot move to another plant.");
            var before = new { r.Title, r.Details, r.LineId };
            r.Title = input.Title.Trim();
            r.Details = input.Details?.Trim() ?? "";
            r.LineId = input.LineId;
            if (!profile.ScopeFor(SampleModule.P.Create).Allows(r)) return Results.Problem(statusCode: 403, title: "You cannot move the request to this line.");
            r.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(http.RequestAborted);
            await audit.WriteAsync(SampleModule.Key, "sample.request.updated", "request", r.Id.ToString(), r.PlantId,
                new { before, after = new { r.Title, r.Details, r.LineId } }, http.RequestAborted);
            return Results.Ok(Dto(r));
        }).RequirePermission(SampleModule.P.Create);

        g.MapDelete("/{id:guid}", async (Guid id, ICurrentAccess current, SampleDbContext db, IAuditWriter audit, HttpContext http) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            var r = await OwnDraftAsync(id, profile, db, http);
            if (r is null) return ModuleResults.NotFound();
            db.Requests.Remove(r);
            await db.SaveChangesAsync(http.RequestAborted);
            await audit.WriteAsync(SampleModule.Key, "sample.request.deleted", "request", r.Id.ToString(), r.PlantId, new { r.Title }, http.RequestAborted);
            return Results.NoContent();
        }).RequirePermission(SampleModule.P.Create);

        g.MapPost("/{id:guid}/submit", async (Guid id, ICurrentAccess current, SampleDbContext db, IAuditWriter audit, TimeProvider clock, HttpContext http) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            var r = await OwnDraftAsync(id, profile, db, http, allowRejected: true);
            if (r is null) return ModuleResults.NotFound();
            var from = r.Status;
            r.Status = RequestStatus.Submitted;
            r.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
            r.DecidedBy = null; r.DecidedUtc = null; r.DecisionNote = null;
            await db.SaveChangesAsync(http.RequestAborted);
            await ApprovalGuard.RecordAsync(audit, SampleModule.Key, "request", r.Id.ToString(), r.PlantId, from, r.Status, null, http.RequestAborted);
            return Results.Ok(Dto(r));
        }).RequirePermission(SampleModule.P.Create);

        g.MapPost("/{id:guid}/decision", async (Guid id, DecisionInput input, ICurrentAccess current, SampleDbContext db, IAuditWriter audit, TimeProvider clock, HttpContext http) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            var r = await profile.ScopeFor(SampleModule.P.Approve).Apply(db.Requests).FirstOrDefaultAsync(x => x.Id == id, http.RequestAborted);
            if (r is null) return ModuleResults.NotFound();

            var check = ApprovalGuard.Check(r.CreatedBy, profile.UserId, r.Status, Pending);
            if (check != ApprovalGuard.Outcome.Allowed)
                return Results.Problem(statusCode: check == ApprovalGuard.Outcome.OwnSubmission ? 403 : 409, title: ApprovalGuard.Message(check));

            var from = r.Status;
            r.Status = input.Approve ? RequestStatus.Approved : RequestStatus.Rejected;
            r.DecidedBy = profile.UserId;
            r.DecidedUtc = r.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
            r.DecisionNote = input.Note?.Trim();
            try { await db.SaveChangesAsync(http.RequestAborted); }
            catch (DbUpdateConcurrencyException) { return Results.Problem(statusCode: 409, title: "Someone else decided this in the meantime."); }
            await ApprovalGuard.RecordAsync(audit, SampleModule.Key, "request", r.Id.ToString(), r.PlantId, from, r.Status, r.DecisionNote, http.RequestAborted);
            return Results.Ok(Dto(r));
        }).RequirePermission(SampleModule.P.Approve);

        g.MapPost("/{id:guid}/attachment", async (Guid id, IFormFile file, ICurrentAccess current, SampleDbContext db, ISecureUploadService uploads,
            IAuditWriter audit, HttpContext http) =>
        {
            var profile = await current.GetAsync(http.RequestAborted);
            var r = await OwnDraftAsync(id, profile, db, http, allowRejected: true);
            if (r is null) return ModuleResults.NotFound();
            var result = await uploads.SaveAsync(SampleModule.Key, file, AttachmentPolicy, http.RequestAborted);
            if (!result.Ok) return ModuleResults.Invalid("file", result.Error!);
            r.AttachmentId = result.File!.Id;
            r.AttachmentName = result.File.OriginalName;
            await db.SaveChangesAsync(http.RequestAborted);
            await audit.WriteAsync(SampleModule.Key, "sample.request.attachment-added", "request", r.Id.ToString(), r.PlantId,
                new { file = result.File.Id, result.File.OriginalName, result.File.Size }, http.RequestAborted);
            return Results.Ok(Dto(r));
        }).RequirePermission(SampleModule.P.Create).DisableAntiforgery();

        g.MapGet("/{id:guid}/attachment", async (Guid id, ICurrentAccess current, SampleDbContext db, ISecureUploadService uploads, HttpContext http) =>
        {
            var scope = (await current.GetAsync(http.RequestAborted)).ScopeFor(SampleModule.P.View);
            var r = await scope.Apply(db.Requests.AsNoTracking()).FirstOrDefaultAsync(x => x.Id == id, http.RequestAborted);
            if (r?.AttachmentId is not { } fileId) return ModuleResults.NotFound();
            var file = await uploads.OpenAsync(SampleModule.Key, fileId, http.RequestAborted);
            return file is null ? ModuleResults.NotFound() : SafeFileResults.Attachment(file.Value.Info, file.Value.Content);
        }).RequirePermission(SampleModule.P.View);
    }

    /// <summary>The user's own request, still editable, and still inside their create scope.</summary>
    private static Task<SampleRequest?> OwnDraftAsync(Guid id, AccessProfile profile, SampleDbContext db, HttpContext http, bool allowRejected = false) =>
        profile.ScopeFor(SampleModule.P.Create).Apply(db.Requests)
            .FirstOrDefaultAsync(r => r.Id == id && r.CreatedBy == profile.UserId &&
                (r.Status == RequestStatus.Draft || (allowRejected && r.Status == RequestStatus.Rejected)), http.RequestAborted);
}
