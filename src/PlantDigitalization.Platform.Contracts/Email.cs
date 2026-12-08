using System.Net;
using System.Text;

namespace PlantDigitalization.Platform.Contracts;

/// <summary>An email a module wants sent. It is stored in the platform outbox and sent in the background, with retries.</summary>
/// <param name="To">Addresses (already resolved from users; users without an address are left out by the caller).</param>
/// <param name="ModuleKey">The module that sends it, for the log and for filtering.</param>
/// <param name="Kind">What it is about, for the log: "submitted", "sent_back", "reminder", "test" …</param>
/// <param name="RelatedId">The record it is about (shown in the log), if any.</param>
public sealed record EmailMessage(
    IReadOnlyCollection<string> To,
    string Subject,
    string HtmlBody,
    string TextBody,
    string ModuleKey,
    string Kind,
    Guid? PlantId = null,
    string? RelatedId = null);

/// <summary>One row of the email log, as an administrator sees it.</summary>
public sealed record EmailLogEntry(
    Guid Id, DateTime CreatedUtc, string Kind, string To, string Subject, string Status, int Attempts, DateTime? SentUtc, string? LastError);

public static class EmailStatuses
{
    public const string Queued = "queued";
    public const string Sending = "sending";
    public const string Sent = "sent";
    /// <summary>Gave up after the last retry.</summary>
    public const string Failed = "failed";
}

/// <summary>The platform's email outbox. Modules queue; the platform sends.</summary>
public interface IEmailQueue
{
    /// <summary>False when email is switched off in the server configuration: messages are still queued and sent once it is on.</summary>
    bool IsConfigured { get; }

    Task<Guid> QueueAsync(EmailMessage message, CancellationToken ct = default);

    /// <summary>An absolute link into the portal ("checksheets/approvals"), or null when the portal address is not configured.</summary>
    string? Link(string relativePath);

    Task<IReadOnlyList<EmailLogEntry>> RecentAsync(string moduleKey, Guid? plantId, int take, CancellationToken ct = default);
}

/// <summary>
/// The one email layout every module uses: a heading, a short introduction, a table of facts, an optional note and a
/// button. Every value is HTML-encoded here, so callers pass plain text.
/// </summary>
public static class EmailLayout
{
    public static (string Html, string Text) Build(
        BrandingInfo brand, string heading, string intro, IReadOnlyList<(string Label, string Value)> facts,
        string? note = null, string? buttonText = null, string? buttonUrl = null)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var h = new StringBuilder();
        h.Append("<!doctype html><html><body style=\"margin:0;padding:0;background:#F3F6FA;font-family:Segoe UI,Arial,sans-serif;color:#121A26\">");
        h.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#F3F6FA;padding:24px 0\"><tr><td align=\"center\">");
        h.Append("<table role=\"presentation\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:600px;width:100%;background:#fff;border-radius:12px;overflow:hidden;border:1px solid #E2E8F0\">");
        h.Append("<tr><td style=\"background:#0072BC;color:#fff;padding:16px 22px\"><div style=\"font-size:12px;opacity:.8\">")
            .Append(E(brand.ProductName)).Append(" · ").Append(E(brand.CustomerName)).Append("</div><div style=\"font-size:18px;font-weight:700;margin-top:2px\">")
            .Append(E(heading)).Append("</div></td></tr>");
        h.Append("<tr><td style=\"padding:20px 22px;font-size:14px;line-height:1.55\"><p style=\"margin:0 0 14px\">").Append(E(intro)).Append("</p>");
        if (facts.Count > 0)
        {
            h.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"width:100%;border-collapse:collapse;font-size:13px\">");
            foreach (var (label, value) in facts)
                h.Append("<tr><td style=\"padding:6px 10px;background:#F7F9FC;border:1px solid #E2E8F0;color:#4A5A73;width:38%\">").Append(E(label))
                    .Append("</td><td style=\"padding:6px 10px;border:1px solid #E2E8F0;font-weight:600\">").Append(E(value)).Append("</td></tr>");
            h.Append("</table>");
        }
        if (!string.IsNullOrWhiteSpace(note))
            h.Append("<p style=\"margin:14px 0 0;padding:10px 12px;background:#FDF0EF;border-left:3px solid #D0342C;border-radius:6px\">").Append(E(note)).Append("</p>");
        if (!string.IsNullOrWhiteSpace(buttonText) && !string.IsNullOrWhiteSpace(buttonUrl))
            h.Append("<p style=\"margin:20px 0 4px\"><a href=\"").Append(E(buttonUrl)).Append("\" style=\"display:inline-block;background:#0072BC;color:#fff;text-decoration:none;font-weight:700;padding:10px 18px;border-radius:8px\">")
                .Append(E(buttonText)).Append("</a></p>");
        h.Append("</td></tr><tr><td style=\"padding:12px 22px;font-size:11px;color:#6B7385;border-top:1px solid #E2E8F0\">This is an automatic message from ")
            .Append(E(brand.ProductName)).Append(". Please do not reply.</td></tr></table></td></tr></table></body></html>");

        var t = new StringBuilder();
        t.AppendLine(heading).AppendLine().AppendLine(intro).AppendLine();
        foreach (var (label, value) in facts) t.Append(label).Append(": ").AppendLine(value);
        if (!string.IsNullOrWhiteSpace(note)) t.AppendLine().AppendLine(note);
        if (!string.IsNullOrWhiteSpace(buttonUrl)) t.AppendLine().Append(buttonText).Append(": ").AppendLine(buttonUrl);
        t.AppendLine().Append("This is an automatic message from ").Append(brand.ProductName).AppendLine(". Please do not reply.");
        return (h.ToString(), t.ToString());
    }
}
