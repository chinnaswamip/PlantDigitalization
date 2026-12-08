namespace PlantDigitalization.Platform.Contracts;

/// <summary>
/// Writes to the core's append-only, hash-chained audit log. The signed-in user, IP address, user agent and
/// correlation id are taken from the current request; modules only say what happened.
/// </summary>
public interface IAuditWriter
{
    /// <param name="moduleKey">The module the action belongs to ("monitoring"); null for core actions.</param>
    /// <param name="action">"&lt;module&gt;.&lt;thing&gt;.&lt;verb&gt;", e.g. "sample.request.approved".</param>
    /// <param name="details">Before/after values or other context. Never passwords, tokens or file contents.</param>
    Task WriteAsync(string? moduleKey, string action, string entityType, string entityId,
        Guid? plantId = null, object? details = null, CancellationToken ct = default);
}

/// <summary>
/// The one rule every approval step follows: nobody decides on their own submission, only open items can be
/// decided, and every status change is audited with its before and after status.
/// </summary>
public static class ApprovalGuard
{
    public enum Outcome { Allowed, OwnSubmission, NotPending }

    public static Outcome Check(Guid submittedBy, Guid decidedBy, string currentStatus, IReadOnlyCollection<string> pendingStatuses) =>
        submittedBy == decidedBy ? Outcome.OwnSubmission
        : !pendingStatuses.Contains(currentStatus) ? Outcome.NotPending
        : Outcome.Allowed;

    public static string Message(Outcome outcome) => outcome switch
    {
        Outcome.OwnSubmission => "You cannot approve or reject your own submission.",
        Outcome.NotPending => "This item is no longer waiting for a decision.",
        _ => "",
    };

    /// <summary>Records a status change in the audit log.</summary>
    public static Task RecordAsync(IAuditWriter audit, string moduleKey, string entityType, string entityId, Guid? plantId,
        string fromStatus, string toStatus, string? note, CancellationToken ct = default) =>
        audit.WriteAsync(moduleKey, $"{moduleKey}.{entityType}.status-changed", entityType, entityId, plantId,
            new { from = fromStatus, to = toStatus, note }, ct);
}
