using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;

namespace PlantDigitalization.Platform.Email;

/// <summary>One email in the outbox (platform.email_outbox). Kept after sending as the email log.</summary>
public sealed class OutboxEmail
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTime CreatedUtc { get; set; }
    public string ModuleKey { get; set; } = "";
    public string Kind { get; set; } = "";
    public Guid? PlantId { get; set; }
    public string? RelatedId { get; set; }
    /// <summary>Addresses separated by ", ".</summary>
    public string ToAddresses { get; set; } = "";
    public string Subject { get; set; } = "";
    public string HtmlBody { get; set; } = "";
    public string TextBody { get; set; } = "";
    public string Status { get; set; } = EmailStatuses.Queued;
    public int Attempts { get; set; }
    public DateTime NextAttemptUtc { get; set; }
    /// <summary>While "sending": when another sender may take it over (a crashed sender's claim expires).</summary>
    public DateTime? LockedUntilUtc { get; set; }
    public DateTime? SentUtc { get; set; }
    public string? LastError { get; set; }
}

public enum EmailMode
{
    /// <summary>Nothing is sent; emails wait in the outbox.</summary>
    Disabled,
    /// <summary>Sent through the SMTP server below.</summary>
    Smtp,
    /// <summary>Written as .eml files to <see cref="EmailOptions.PickupDirectory"/> (development and testing).</summary>
    Pickup,
}

/// <summary>Section "Email". The SMTP password belongs in the protected secrets file, never in appsettings.</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public EmailMode Mode { get; set; } = EmailMode.Disabled;
    /// <summary>The portal's public address, for links in emails: "https://portal.example.com/". Empty: no links.</summary>
    public string PortalBaseUrl { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "Plant Digitalization";
    public string PickupDirectory { get; set; } = "";
    public SmtpSettings Smtp { get; set; } = new();
    public int PollSeconds { get; set; } = 15;
    public int MaxAttempts { get; set; } = 6;
    /// <summary>Run the background sender in this process (the API); off in other processes.</summary>
    public bool RunDispatcher { get; set; } = true;

    public sealed class SmtpSettings
    {
        public string Host { get; set; } = "";
        public int Port { get; set; } = 587;
        /// <summary>StartTls (port 587), SslOnConnect (465) or None (internal relay only).</summary>
        public string Security { get; set; } = "StartTls";
        public string UserName { get; set; } = "";
        public string Password { get; set; } = "";
    }
}

public sealed class EmailQueue(PlatformDbContext db, IOptions<EmailOptions> options, TimeProvider clock) : IEmailQueue
{
    public bool IsConfigured => options.Value.Mode != EmailMode.Disabled;

    public async Task<Guid> QueueAsync(EmailMessage m, CancellationToken ct = default)
    {
        var to = m.To.Select(a => a.Trim()).Where(a => a.Length > 0 && MailboxAddress.TryParse(a, out _)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (to.Count == 0) throw new ArgumentException("No valid recipient.", nameof(m));
        var now = clock.GetUtcNow().UtcDateTime;
        var e = new OutboxEmail
        {
            CreatedUtc = now, ModuleKey = m.ModuleKey, Kind = m.Kind, PlantId = m.PlantId, RelatedId = m.RelatedId,
            ToAddresses = Truncate(string.Join(", ", to), 2000), Subject = Truncate(m.Subject.ReplaceLineEndings(" "), 300),
            HtmlBody = m.HtmlBody, TextBody = m.TextBody, NextAttemptUtc = now,
        };
        db.Add(e);
        await db.SaveChangesAsync(ct);
        return e.Id;
    }

    public string? Link(string relativePath)
    {
        var b = options.Value.PortalBaseUrl.Trim();
        if (b.Length == 0 || !Uri.TryCreate(b.EndsWith('/') ? b : b + "/", UriKind.Absolute, out var root) || root.Scheme is not ("https" or "http")) return null;
        return new Uri(root, relativePath.TrimStart('/')).ToString();
    }

    public async Task<IReadOnlyList<EmailLogEntry>> RecentAsync(string moduleKey, Guid? plantId, int take, CancellationToken ct = default) =>
        await db.EmailOutbox.AsNoTracking().Where(e => e.ModuleKey == moduleKey && (plantId == null || e.PlantId == plantId))
            .OrderByDescending(e => e.CreatedUtc).Take(Math.Clamp(take, 1, 500))
            .Select(e => new EmailLogEntry(e.Id, e.CreatedUtc, e.Kind, e.ToAddresses, e.Subject, e.Status, e.Attempts, e.SentUtc, e.LastError))
            .ToListAsync(ct);

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];
}

/// <summary>Hands one message to the mail system.</summary>
public interface IEmailTransport
{
    Task SendAsync(MimeMessage message, CancellationToken ct);
}

public sealed class EmailTransport(IOptions<EmailOptions> options) : IEmailTransport
{
    public async Task SendAsync(MimeMessage message, CancellationToken ct)
    {
        var o = options.Value;
        if (o.Mode == EmailMode.Pickup)
        {
            var dir = o.PickupDirectory.Length > 0 ? o.PickupDirectory : Path.Combine(AppContext.BaseDirectory, "mail-pickup");
            Directory.CreateDirectory(dir);
            await message.WriteToAsync(Path.Combine(dir, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.eml"), ct);
            return;
        }
        using var smtp = new SmtpClient { Timeout = 30_000 };
        var security = o.Smtp.Security switch
        {
            "SslOnConnect" => SecureSocketOptions.SslOnConnect,
            "None" => SecureSocketOptions.None,
            _ => SecureSocketOptions.StartTls,
        };
        await smtp.ConnectAsync(o.Smtp.Host, o.Smtp.Port, security, ct);
        if (o.Smtp.UserName.Length > 0) await smtp.AuthenticateAsync(o.Smtp.UserName, o.Smtp.Password, ct);
        await smtp.SendAsync(message, ct);
        await smtp.DisconnectAsync(true, ct);
    }
}

/// <summary>
/// Sends queued emails. Safe with several processes: rows are claimed with FOR UPDATE SKIP LOCKED, a claim expires
/// after five minutes, and a failed send is retried with growing delays (1, 5, 15, 60, 240 min) before it is marked failed.
/// </summary>
public sealed class EmailDispatcher(IServiceScopeFactory scopes, IOptions<EmailOptions> options, TimeProvider clock, ILogger<EmailDispatcher> log)
    : BackgroundService
{
    private static readonly int[] DelayMinutes = [1, 5, 15, 60, 240];

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!options.Value.RunDispatcher) return;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (options.Value.Mode != EmailMode.Disabled)
                    while (await DispatchOnceAsync(stop) > 0) { }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Email dispatch failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, options.Value.PollSeconds)), clock, stop); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Claims and sends up to 20 due emails; returns how many were attempted.</summary>
    public async Task<int> DispatchOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var transport = scope.ServiceProvider.GetRequiredService<IEmailTransport>();
        var o = options.Value;
        var now = clock.GetUtcNow().UtcDateTime;

        var batch = await db.EmailOutbox.FromSqlInterpolated($"""
            UPDATE platform.email_outbox SET status = {EmailStatuses.Sending}, locked_until_utc = {now.AddMinutes(5)}
            WHERE id IN (SELECT id FROM platform.email_outbox
                         WHERE (status = {EmailStatuses.Queued} AND next_attempt_utc <= {now})
                            OR (status = {EmailStatuses.Sending} AND locked_until_utc < {now})
                         ORDER BY created_utc LIMIT 20 FOR UPDATE SKIP LOCKED)
            RETURNING *
            """).AsNoTracking().ToListAsync(ct);

        foreach (var e in batch)
        {
            string? error = null;
            try { await transport.SendAsync(ToMime(e, o), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { error = ex.GetType().Name + ": " + ex.Message; }

            e.Attempts++;
            e.LockedUntilUtc = null;
            var at = clock.GetUtcNow().UtcDateTime;
            if (error is null) { e.Status = EmailStatuses.Sent; e.SentUtc = at; e.LastError = null; }
            else
            {
                e.LastError = error.Length > 1000 ? error[..1000] : error;
                if (e.Attempts >= o.MaxAttempts) e.Status = EmailStatuses.Failed;
                else { e.Status = EmailStatuses.Queued; e.NextAttemptUtc = at.AddMinutes(DelayMinutes[Math.Min(e.Attempts - 1, DelayMinutes.Length - 1)]); }
                log.LogWarning("Email {Id} ({Kind}) attempt {Attempt} failed: {Error}", e.Id, e.Kind, e.Attempts, error);
            }
            db.Attach(e).State = EntityState.Modified;
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
        return batch.Count;
    }

    private static MimeMessage ToMime(OutboxEmail e, EmailOptions o)
    {
        var m = new MimeMessage();
        m.From.Add(new MailboxAddress(o.FromName, o.FromAddress));
        foreach (var a in e.ToAddresses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) m.To.Add(MailboxAddress.Parse(a));
        m.Subject = e.Subject;
        m.MessageId = $"{e.Id:N}@{(o.FromAddress.Contains('@') ? o.FromAddress.Split('@')[1] : "portal.local")}";
        m.Body = new BodyBuilder { HtmlBody = e.HtmlBody, TextBody = e.TextBody }.ToMessageBody();
        return m;
    }
}
