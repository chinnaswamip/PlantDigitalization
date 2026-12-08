using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.CheckSheets.Data;
using PlantDigitalization.Modules.CheckSheets.Domain;
using PlantDigitalization.Modules.CheckSheets.Services;
using PlantDigitalization.Platform.Contracts;
using P = PlantDigitalization.Modules.CheckSheets.CheckSheetPermissions;

namespace PlantDigitalization.Modules.CheckSheets.Endpoints;

public sealed record ProfileInput(
    [property: StringLength(20)] string? EmployeeId,
    [property: Required, StringLength(60)] string Designation,
    Guid? DepartmentId,
    [property: StringLength(4)] string? ShiftCode,
    [property: StringLength(100)] string? EngineerName,
    Guid? ApproverUserId,
    bool AllSheets,
    [property: MaxLength(200)] IReadOnlyList<Guid>? TemplateIds,
    bool ReceiveEmails = true);

public sealed record NotificationInput(
    bool OnSubmitted,
    bool OnSentBack,
    bool OnApproved,
    bool ReminderEnabled,
    [property: Range(1, 720)] int ReminderAfterHours,
    TimeOnly ReminderTime);

public sealed record ShiftInput([property: Required, StringLength(4)] string Code, TimeOnly Start, TimeOnly End);

public sealed record DepartmentInput(
    [property: Required, StringLength(16), RegularExpression("^[A-Za-z0-9-]+$")] string Code,
    [property: Required, StringLength(100)] string Name,
    Guid? HeadUserId,
    [property: StringLength(100)] string? EngineerName,
    [property: MaxLength(200)] IReadOnlyList<Guid> TemplateIds,
    bool ApplyToOperators,
    bool IsActive = true);

public sealed record MachineInput(
    [property: Required, StringLength(40)] string MachineType,
    [property: Required, StringLength(20)] string SerialNo,
    [property: Required, StringLength(40)] string Kind,
    bool IsActive);

/// <summary>Admin Settings: users &amp; access (module profile), shifts, departments &amp; check sheets, machines.</summary>
public static class CheckSheetSettingsEndpoints
{
    private static IResult Denied() => Results.Problem(statusCode: 403, title: "Only a check-sheet admin can change these settings.");

    public static void Map(RouteGroupBuilder g)
    {
        var s = g.MapGroup("/settings");

        s.MapGet("", async (Guid plantId, CheckSheetContext ctx, CheckSheetsDbContext db, IUserDirectory users, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Settings)) return Denied();
            var ct = http.RequestAborted;
            var people = new Dictionary<Guid, (UserInfo User, HashSet<string> Can)>();
            foreach (var perm in P.All.Select(p => p.Key))
                foreach (var u in await users.WithPermissionAsync(perm, plantId, ct))
                {
                    if (!people.TryGetValue(u.Id, out var x)) people[u.Id] = x = (u, new HashSet<string>());
                    x.Can.Add(perm);
                }
            var profiles = await db.UserProfiles.AsNoTracking().Include(p => p.Templates).Where(p => p.PlantId == plantId).ToDictionaryAsync(p => p.UserId, ct);
            return Results.Ok(new
            {
                Users = people.Values.OrderBy(x => x.User.DisplayName).Select(x =>
                {
                    profiles.TryGetValue(x.User.Id, out var p);
                    var role = x.Can.Contains(P.Settings) ? "admin" : x.Can.Contains(P.Approve) ? "manager" : "operator";
                    return new
                    {
                        x.User.Id, x.User.UserName, x.User.DisplayName, x.User.IsActive, HasEmail = !string.IsNullOrEmpty(x.User.Email), Role = role,
                        Profile = p is null ? null : new
                        {
                            p.EmployeeId, p.Designation, p.DepartmentId, p.ShiftCode, p.EngineerName, p.ApproverUserId, p.AllSheets, p.ReceiveEmails,
                            TemplateIds = p.Templates.Select(t => t.TemplateId),
                        },
                    };
                }),
                Departments = await db.Departments.AsNoTracking().Include(d => d.Templates).Where(d => d.PlantId == plantId).OrderBy(d => d.SortOrder)
                    .Select(d => new { d.Id, d.Code, d.Name, d.HeadUserId, d.EngineerName, d.IsActive, TemplateIds = d.Templates.Select(t => t.TemplateId) }).ToListAsync(ct),
                Shifts = await db.Shifts.AsNoTracking().Where(x => x.PlantId == plantId).OrderBy(x => x.SortOrder)
                    .Select(x => new { x.Code, Start = x.StartTime.ToString("HH:mm"), End = x.EndTime.ToString("HH:mm"), x.Symbol }).ToListAsync(ct),
                Machines = await db.Machines.AsNoTracking().Where(m => m.PlantId == plantId).OrderBy(m => m.SortOrder).ToListAsync(ct),
            });
        }).RequirePermission(P.Settings);

        s.MapPut("/users/{userId:guid}", async (Guid plantId, Guid userId, ProfileInput input, CheckSheetContext ctx, CheckSheetsDbContext db,
            IUserDirectory users, IAuditWriter audit, TimeProvider clock, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Settings)) return Denied();
            var ct = http.RequestAborted;
            // Only users who already hold a check-sheet permission in this plant can be profiled here.
            var inPlant = false;
            foreach (var perm in P.All.Select(p => p.Key))
                if ((await users.WithPermissionAsync(perm, plantId, ct)).Any(u => u.Id == userId)) { inPlant = true; break; }
            if (!inPlant) return ModuleResults.NotFound();

            if (input.DepartmentId is { } d && !await db.Departments.AnyAsync(x => x.Id == d && x.PlantId == plantId, ct)) return ModuleResults.Invalid("departmentId", "Choose a department of this plant.");
            if (input.ShiftCode is { Length: > 0 } sc && sc != "G" && !await db.Shifts.AnyAsync(x => x.PlantId == plantId && x.Code == sc, ct)) return ModuleResults.Invalid("shiftCode", "Choose a shift.");
            if (input.ApproverUserId is { } a && !(await users.WithPermissionAsync(P.Approve, plantId, ct)).Any(u => u.Id == a)) return ModuleResults.Invalid("approverUserId", "The approver must be a manager or admin of this plant.");
            if (input.ApproverUserId == userId) return ModuleResults.Invalid("approverUserId", "A user cannot approve their own check sheets.");
            var empId = input.EmployeeId?.Trim();
            if (!string.IsNullOrEmpty(empId) && await db.UserProfiles.AnyAsync(x => x.PlantId == plantId && x.EmployeeId == empId && x.UserId != userId, ct))
                return ModuleResults.Invalid("employeeId", "That Employee ID is already used by another user.");
            var templates = (input.TemplateIds ?? Array.Empty<Guid>()).Distinct().ToList();
            var known = await db.Templates.Where(t => templates.Contains(t.Id)).Select(t => t.Id).ToListAsync(ct);
            if (known.Count != templates.Count) return ModuleResults.Invalid("templateIds", "Unknown check sheet.");

            var p = await db.UserProfiles.Include(x => x.Templates).FirstOrDefaultAsync(x => x.UserId == userId, ct);
            var before = p is null ? null : new { p.EmployeeId, p.Designation, p.DepartmentId, p.ShiftCode, p.EngineerName, p.ApproverUserId, p.AllSheets, p.ReceiveEmails, sheets = p.Templates.Count };
            if (p is null) { p = new UserProfile { UserId = userId, PlantId = plantId }; db.UserProfiles.Add(p); }
            else if (p.PlantId != plantId) return ModuleResults.Invalid("userId", "This user's check-sheet profile belongs to another plant.");
            p.EmployeeId = string.IsNullOrEmpty(empId) ? null : empId;
            p.Designation = input.Designation.Trim();
            p.DepartmentId = input.DepartmentId;
            p.ShiftCode = input.ShiftCode is { Length: > 0 } x && x != "G" ? x : null;
            p.EngineerName = string.IsNullOrWhiteSpace(input.EngineerName) ? null : input.EngineerName.Trim();
            p.ApproverUserId = input.ApproverUserId;
            p.AllSheets = input.AllSheets;
            p.ReceiveEmails = input.ReceiveEmails;
            p.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
            p.UpdatedBy = me.UserId;
            p.Templates.RemoveAll(t => !templates.Contains(t.TemplateId));
            p.Templates.AddRange(templates.Where(id => p.Templates.All(t => t.TemplateId != id)).Select(id => new UserTemplate { UserId = userId, TemplateId = id }));
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.user-profile.saved", "user", userId.ToString(), plantId,
                new { before, after = new { p.EmployeeId, p.Designation, p.DepartmentId, p.ShiftCode, p.EngineerName, p.ApproverUserId, p.AllSheets, p.ReceiveEmails, sheets = templates.Count } }, ct);
            return Results.NoContent();
        }).RequirePermission(P.Settings);

        // ------------------------------------------------------------------ email notifications
        s.MapGet("/notifications", async (Guid plantId, CheckSheetContext ctx, CheckSheetNotifier notify, IEmailQueue email, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Settings)) return Denied();
            var x = await notify.SettingsAsync(plantId, http.RequestAborted);
            return Results.Ok(new
            {
                x.OnSubmitted, x.OnSentBack, x.OnApproved, x.ReminderEnabled, x.ReminderAfterHours, ReminderTime = x.ReminderTime.ToString("HH:mm"),
                x.LastReminderDate, EmailConfigured = email.IsConfigured, LinksConfigured = email.Link("checksheets") is not null,
            });
        }).RequirePermission(P.Settings);

        s.MapPut("/notifications", async (Guid plantId, NotificationInput input, CheckSheetContext ctx, CheckSheetsDbContext db, IAuditWriter audit,
            TimeProvider clock, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Settings)) return Denied();
            var ct = http.RequestAborted;
            var x = await db.NotificationSettings.FirstOrDefaultAsync(n => n.PlantId == plantId, ct);
            if (x is null) { x = new NotificationSettings { PlantId = plantId }; db.NotificationSettings.Add(x); }
            var before = new { x.OnSubmitted, x.OnSentBack, x.OnApproved, x.ReminderEnabled, x.ReminderAfterHours, x.ReminderTime };
            x.OnSubmitted = input.OnSubmitted;
            x.OnSentBack = input.OnSentBack;
            x.OnApproved = input.OnApproved;
            x.ReminderEnabled = input.ReminderEnabled;
            x.ReminderAfterHours = input.ReminderAfterHours;
            x.ReminderTime = input.ReminderTime;
            x.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
            x.UpdatedBy = me.UserId;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.notifications.saved", "plant", plantId.ToString(), plantId, new { before, after = input }, ct);
            return Results.NoContent();
        }).RequirePermission(P.Settings);

        // a test email to the signed-in admin's own address
        s.MapPost("/notifications/test", async (Guid plantId, CheckSheetContext ctx, CheckSheetNotifier notify, IUserDirectory users, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Settings)) return Denied();
            var u = (await users.FindAsync(new[] { me.UserId }, http.RequestAborted)).FirstOrDefault();
            if (u?.Email is not { Length: > 3 } to) return ModuleResults.Invalid("email", "Your user has no email address. Add it in the portal's user administration first.");
            await notify.TestAsync(to, me.Name, plantId, http.RequestAborted);
            return Results.Ok(new { To = to });
        }).RequirePermission(P.Settings);

        s.MapGet("/notifications/log", async (Guid plantId, CheckSheetContext ctx, IEmailQueue email, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Settings)) return Denied();
            return Results.Ok(await email.RecentAsync(CheckSheetsModule.Key, plantId, 100, http.RequestAborted));
        }).RequirePermission(P.Settings);

        s.MapPut("/shifts", async (Guid plantId, IReadOnlyList<ShiftInput> input, CheckSheetContext ctx, CheckSheetsDbContext db, IAuditWriter audit, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Settings)) return Denied();
            var rows = await db.Shifts.Where(x => x.PlantId == plantId).ToListAsync(http.RequestAborted);
            foreach (var i in input)
            {
                var row = rows.FirstOrDefault(r => r.Code == i.Code);
                if (row is null) return ModuleResults.Invalid("code", $"Unknown shift '{i.Code}'.");
                row.StartTime = i.Start;
                row.EndTime = i.End;
            }
            await db.SaveChangesAsync(http.RequestAborted);
            await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.shifts.saved", "plant", plantId.ToString(), plantId, input, http.RequestAborted);
            return Results.NoContent();
        }).RequirePermission(P.Settings);

        s.MapPost("/departments", (Guid plantId, DepartmentInput input, CheckSheetContext ctx, CheckSheetsDbContext db, IUserDirectory users, IAuditWriter audit, HttpContext http) =>
            SaveDepartmentAsync(plantId, null, input, ctx, db, users, audit, http)).RequirePermission(P.Settings);

        s.MapPut("/departments/{id:guid}", (Guid plantId, Guid id, DepartmentInput input, CheckSheetContext ctx, CheckSheetsDbContext db, IUserDirectory users, IAuditWriter audit, HttpContext http) =>
            SaveDepartmentAsync(plantId, id, input, ctx, db, users, audit, http)).RequirePermission(P.Settings);

        s.MapDelete("/departments/{id:guid}", async (Guid plantId, Guid id, CheckSheetContext ctx, CheckSheetsDbContext db, IAuditWriter audit, HttpContext http) =>
        {
            var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
            if (me is null || !me.Can(P.Settings)) return Denied();
            var d = await db.Departments.FirstOrDefaultAsync(x => x.Id == id && x.PlantId == plantId, http.RequestAborted);
            if (d is null) return ModuleResults.NotFound();
            if (await db.UserProfiles.AnyAsync(u => u.DepartmentId == id, http.RequestAborted) || await db.Submissions.AnyAsync(x => x.DepartmentId == id, http.RequestAborted))
                return ModuleResults.Invalid("department", "This department has users or records. Deactivate it instead.");
            db.Departments.Remove(d);
            await db.SaveChangesAsync(http.RequestAborted);
            await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.department.deleted", "department", id.ToString(), plantId, new { d.Code, d.Name }, http.RequestAborted);
            return Results.NoContent();
        }).RequirePermission(P.Settings);

        s.MapPost("/machines", (Guid plantId, MachineInput input, CheckSheetContext ctx, CheckSheetsDbContext db, IAuditWriter audit, HttpContext http) =>
            SaveMachineAsync(plantId, null, input, ctx, db, audit, http)).RequirePermission(P.Settings);

        s.MapPut("/machines/{id:guid}", (Guid plantId, Guid id, MachineInput input, CheckSheetContext ctx, CheckSheetsDbContext db, IAuditWriter audit, HttpContext http) =>
            SaveMachineAsync(plantId, id, input, ctx, db, audit, http)).RequirePermission(P.Settings);
    }

    private static async Task<IResult> SaveDepartmentAsync(Guid plantId, Guid? id, DepartmentInput input, CheckSheetContext ctx, CheckSheetsDbContext db,
        IUserDirectory users, IAuditWriter audit, HttpContext http)
    {
        var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
        if (me is null || !me.Can(P.Settings)) return Denied();
        var ct = http.RequestAborted;
        var code = input.Code.Trim().ToUpperInvariant();
        if (await db.Departments.AnyAsync(x => x.PlantId == plantId && x.Code == code && x.Id != id, ct)) return ModuleResults.Invalid("code", "That code is already used.");
        if (input.HeadUserId is { } h && !(await users.WithPermissionAsync(P.Approve, plantId, ct)).Any(u => u.Id == h)) return ModuleResults.Invalid("headUserId", "The head must be a manager or admin of this plant.");
        var templates = input.TemplateIds.Distinct().ToList();
        if (await db.Templates.CountAsync(t => templates.Contains(t.Id), ct) != templates.Count) return ModuleResults.Invalid("templateIds", "Unknown check sheet.");

        Department d;
        if (id is { } existing)
        {
            var found = await db.Departments.Include(x => x.Templates).FirstOrDefaultAsync(x => x.Id == existing && x.PlantId == plantId, ct);
            if (found is null) return ModuleResults.NotFound();
            d = found;
        }
        else
        {
            d = new Department { PlantId = plantId, SortOrder = await db.Departments.CountAsync(x => x.PlantId == plantId, ct) + 1 };
            db.Departments.Add(d);
        }
        d.Code = code;
        d.Name = input.Name.Trim();
        d.HeadUserId = input.HeadUserId;
        d.EngineerName = string.IsNullOrWhiteSpace(input.EngineerName) ? null : input.EngineerName.Trim();
        d.IsActive = input.IsActive;
        d.Templates.RemoveAll(t => !templates.Contains(t.TemplateId));
        d.Templates.AddRange(templates.Where(t => d.Templates.All(x => x.TemplateId != t)).Select(t => new DepartmentTemplate { DepartmentId = d.Id, TemplateId = t }));

        if (id is not null && input.ApplyToOperators)
        {
            var profiles = await db.UserProfiles.Include(p => p.Templates).Where(p => p.DepartmentId == d.Id).ToListAsync(ct);
            foreach (var p in profiles)
            {
                p.AllSheets = false;
                p.Templates.RemoveAll(t => !templates.Contains(t.TemplateId));
                p.Templates.AddRange(templates.Where(t => p.Templates.All(x => x.TemplateId != t)).Select(t => new UserTemplate { UserId = p.UserId, TemplateId = t }));
            }
        }
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.department.saved", "department", d.Id.ToString(), plantId,
            new { d.Code, d.Name, d.HeadUserId, d.EngineerName, d.IsActive, sheets = templates.Count, input.ApplyToOperators }, ct);
        return Results.Ok(new { d.Id });
    }

    private static async Task<IResult> SaveMachineAsync(Guid plantId, Guid? id, MachineInput input, CheckSheetContext ctx, CheckSheetsDbContext db, IAuditWriter audit, HttpContext http)
    {
        var me = await ctx.ForPlantAsync(plantId, http.RequestAborted);
        if (me is null || !me.Can(P.Settings)) return Denied();
        var code = $"{input.MachineType.Trim()} / {input.SerialNo.Trim()}";
        if (await db.Machines.AnyAsync(m => m.PlantId == plantId && m.Code == code && m.Id != id, http.RequestAborted)) return ModuleResults.Invalid("serialNo", "That machine already exists.");
        Machine m;
        if (id is { } existing)
        {
            var found = await db.Machines.FirstOrDefaultAsync(x => x.Id == existing && x.PlantId == plantId, http.RequestAborted);
            if (found is null) return ModuleResults.NotFound();
            m = found;
        }
        else
        {
            m = new Machine { PlantId = plantId, SortOrder = await db.Machines.CountAsync(x => x.PlantId == plantId, http.RequestAborted) + 1 };
            db.Machines.Add(m);
        }
        m.Code = code;
        m.MachineType = input.MachineType.Trim();
        m.SerialNo = input.SerialNo.Trim();
        m.Kind = input.Kind.Trim();
        m.IsActive = input.IsActive;
        await db.SaveChangesAsync(http.RequestAborted);
        await audit.WriteAsync(CheckSheetsModule.Key, "checksheets.machine.saved", "machine", m.Id.ToString(), plantId, input, http.RequestAborted);
        return Results.Ok(new { m.Id });
    }
}
