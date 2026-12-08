using Microsoft.EntityFrameworkCore;
using PlantDigitalization.Modules.CheckSheets.Data;
using PlantDigitalization.Modules.CheckSheets.Domain;
using PlantDigitalization.Platform.Contracts;

namespace PlantDigitalization.Modules.CheckSheets.Services;

/// <summary>Who the signed-in user is for the check sheets of one plant.</summary>
public sealed record CheckSheetUser(
    Guid UserId,
    string Name,
    Guid PlantId,
    AccessProfile Access,
    UserProfile? Profile,
    Department? Department,
    string? ShiftCode,
    string? EngineerName,
    Guid? ApproverUserId,
    string? ApproverName,
    IReadOnlySet<Guid> TemplateIds)
{
    public bool Can(string permission) => Access.Has(permission, PlantId);
    /// <summary>Admins (settings) see and decide every team's submissions; managers only their own team's.</summary>
    public bool SeesAllTeams => Can(CheckSheetPermissions.Settings);
}

/// <summary>
/// Resolves the check-sheet view of the current user: their module profile, department, assigned shift, the sheets
/// mapped to them, the engineer auto-filled on their sheets and the person who approves them.
/// </summary>
public sealed class CheckSheetContext(CheckSheetsDbContext db, ICurrentAccess current, IUserDirectory users)
{
    public async Task<CheckSheetUser?> ForPlantAsync(Guid plantId, CancellationToken ct)
    {
        var access = await current.GetAsync(ct);
        if (!access.IsAuthenticated || !access.Plants.Any(p => p.PlantId == plantId)) return null;

        var profile = await db.UserProfiles.AsNoTracking().Include(p => p.Templates)
            .FirstOrDefaultAsync(p => p.UserId == access.UserId && p.PlantId == plantId, ct);
        var dept = profile?.DepartmentId is { } d
            ? await db.Departments.AsNoTracking().Include(x => x.Templates).FirstOrDefaultAsync(x => x.Id == d, ct)
            : await db.Departments.AsNoTracking().Include(x => x.Templates).Where(x => x.PlantId == plantId && x.IsActive).OrderBy(x => x.SortOrder).FirstOrDefaultAsync(ct);

        // Sheets: operators are limited to their mapping (or their department's sheets); everyone else sees the department's sheets.
        var all = await db.Templates.AsNoTracking().Where(t => t.IsActive && t.Versions.Any(v => v.Status == VersionStatuses.Published)).Select(t => t.Id).ToListAsync(ct);
        IEnumerable<Guid> ids = dept is null ? all : dept.Templates.Select(t => t.TemplateId);
        var operatorOnly = access.Has(CheckSheetPermissions.Fill, plantId) && !access.Has(CheckSheetPermissions.Approve, plantId) && !access.Has(CheckSheetPermissions.Settings, plantId);
        if (operatorOnly && profile is { AllSheets: false } && profile.Templates.Count > 0)
            ids = ids.Intersect(profile.Templates.Select(t => t.TemplateId));
        if (access.IsSuperAdmin || access.Has(CheckSheetPermissions.Settings, plantId)) ids = all;

        var approverId = profile?.ApproverUserId ?? dept?.HeadUserId;
        var approverName = approverId is { } a ? (await users.FindAsync(new[] { a }, ct)).FirstOrDefault()?.DisplayName : null;
        var me = (await users.FindAsync(new[] { access.UserId }, ct)).FirstOrDefault();

        return new CheckSheetUser(access.UserId, me?.DisplayName is { Length: > 0 } n ? n : access.UserName, plantId, access, profile, dept,
            profile?.ShiftCode, profile?.EngineerName ?? dept?.EngineerName, approverId, approverName, ids.Where(all.Contains).ToHashSet());
    }
}
