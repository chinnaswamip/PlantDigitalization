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
    /// <summary>
    /// Microsoft 365 through Microsoft Graph (sendMail) with an app token (client credentials). The sender is
    /// <see cref="EmailOptions.FromAddress"/>; restrict the app to that mailbox with an Exchange application access policy.
    /// </summary>
    Graph,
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
    public OAuthSettings OAuth { get; set; } = new();
    public int PollSeconds { get; set; } = 15;
    public int MaxAttempts { get; set; } = 6;
    /// <summary>Run the background sender in this process (the API); off in other processes.</summary>
    public bool RunDispatcher { get; set; } = true;

    /// <summary>Microsoft Entra app registration used for <see cref="EmailMode.Graph"/>. The secret belongs in the secrets store.</summary>
    public sealed class OAuthSettings
    {
        public string TenantId { get; set; } = "";
        public string ClientId { get; set; } = "";
        public string ClientSecret { get; set; } = "";
    }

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

public sealed class EmailTransport(IOptions<EmailOptions> options, IHttpClientFactory http, TimeProvider clock) : IEmailTransport
{
    public const string HttpClientName = "email-graph";
    private static readonly SemaphoreSlim TokenLock = new(1, 1);
    private static (string Key, string Token, DateTime ExpiresUtc)? token;

    public async Task SendAsync(MimeMessage message, CancellationToken ct)
    {
        var o = options.Value;
        if (o.Mode == EmailMode.Graph)
        {
            await SendGraphAsync(message, o, ct);
            return;
        }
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

    /// <summary>POST /users/{sender}/sendMail with the message in MIME form (base64), as Microsoft Graph accepts it.</summary>
    private async Task SendGraphAsync(MimeMessage message, EmailOptions o, CancellationToken ct)
    {
        if (o.OAuth.TenantId.Length == 0 || o.OAuth.ClientId.Length == 0 || o.OAuth.ClientSecret.Length == 0 || o.FromAddress.Length == 0)
            throw new InvalidOperationException("Email:OAuth (TenantId, ClientId, ClientSecret) and Email:FromAddress must be set for Graph mode.");
        var bearer = await TokenAsync(o, ct);
        using var mime = new MemoryStream();
        await message.WriteToAsync(mime, ct);
        var client = http.CreateClient(HttpClientName);
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(o.FromAddress)}/sendMail")
        {
            Content = new StringContent(Convert.ToBase64String(mime.ToArray()), System.Text.Encoding.ASCII, "text/plain"),
        };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
        using var res = await client.SendAsync(req, ct);
        if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized) token = null;
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Microsoft Graph refused the email ({(int)res.StatusCode}): {Short(await res.Content.ReadAsStringAsync(ct))}");
    }

    /// <summary>An app token for Graph (client credentials), cached until shortly before it expires. Never logged.</summary>
    private async Task<string> TokenAsync(EmailOptions o, CancellationToken ct)
    {
        var key = o.OAuth.TenantId + "|" + o.OAuth.ClientId;
        var now = clock.GetUtcNow().UtcDateTime;
        if (token is { } t && t.Key == key && t.ExpiresUtc > now) return t.Token;
        await TokenLock.WaitAsync(ct);
        try
        {
            if (token is { } t2 && t2.Key == key && t2.ExpiresUtc > now) return t2.Token;
            var client = http.CreateClient(HttpClientName);
            using var res = await client.PostAsync($"https://login.microsoftonline.com/{Uri.EscapeDataString(o.OAuth.TenantId)}/oauth2/v2.0/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = o.OAuth.ClientId, ["client_secret"] = o.OAuth.ClientSecret,
                    ["scope"] = "https://graph.microsoft.com/.default", ["grant_type"] = "client_credentials",
                }), ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Microsoft sign-in for email failed ({(int)res.StatusCode}): {Short(body)}");
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var access = doc.RootElement.GetProperty("access_token").GetString() ?? throw new InvalidOperationException("No access token returned.");
            var seconds = doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var x) ? x : 3600;
            token = (key, access, now.AddSeconds(Math.Max(60, seconds - 300)));
            return access;
        }
        finally { TokenLock.Release(); }
    }

    /// <summary>The error part of a Microsoft response, without tokens, trimmed for the email log.</summary>
    private static string Short(string body)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var r = doc.RootElement;
            if (r.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == System.Text.Json.JsonValueKind.Object)
                    return $"{err.GetProperty("code").GetString()}: {(err.TryGetProperty("message", out var m) ? m.GetString() : "")}";
                return $"{err.GetString()}: {(r.TryGetProperty("error_description", out var d) ? d.GetString()?.Split('\r', '\n')[0] : "")}";
            }
        }
        catch (System.Text.Json.JsonException) { }
        return body.Length > 300 ? body[..300] : body;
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
