using Microsoft.AspNetCore.Http;

namespace PlantDigitalization.Platform.Contracts;

/// <summary>File kinds the shared upload service can verify by content, not just by name.</summary>
public enum UploadKind { Pdf, Png, Jpeg, Webp, Xlsx, Docx, Csv }

/// <summary>What one upload endpoint accepts.</summary>
public sealed record UploadPolicy(IReadOnlySet<UploadKind> Kinds, long MaxBytes)
{
    public static UploadPolicy Of(long maxBytes, params UploadKind[] kinds) => new(kinds.ToHashSet(), maxBytes);
}

/// <summary>Stored file metadata. The bytes live outside the web root under a random name.</summary>
public sealed record StoredFileInfo(Guid Id, string ModuleKey, string OriginalName, string ContentType, long Size, string Sha256,
    string ScanStatus, Guid UploadedBy, DateTime UploadedUtc);

public sealed record UploadResult(StoredFileInfo? File, string? Error)
{
    public bool Ok => File is not null;
}

public static class ScanStatuses
{
    /// <summary>No scanner configured: the file is available, and recorded as not scanned.</summary>
    public const string NotScanned = "not-scanned";
    public const string Clean = "clean";
    public const string Infected = "infected";
}

/// <summary>
/// Accepts an uploaded file only when its extension is allowed AND its content matches that type, it is within
/// the size limit, it carries no macros, and the antivirus hook passes it. Modules keep only the returned id.
/// </summary>
public interface ISecureUploadService
{
    Task<UploadResult> SaveAsync(string moduleKey, IFormFile file, UploadPolicy policy, CancellationToken ct = default);

    /// <summary>Opens a stored file of this module. The caller checks permission and scope first.</summary>
    Task<(StoredFileInfo Info, Stream Content)?> OpenAsync(string moduleKey, Guid fileId, CancellationToken ct = default);
}

/// <summary>Antivirus hook. The default implementation records files as not scanned.</summary>
public interface IFileScanner
{
    Task<string> ScanAsync(Stream content, string fileName, CancellationToken ct = default);
}

/// <summary>Reads spreadsheets without evaluating formulas, with zip-bomb limits. Values come back as text.</summary>
public interface ISafeSpreadsheetReader
{
    /// <summary>The first worksheet's used range (or the CSV), as rows of cell text. Throws <see cref="InvalidDataException"/> for unsafe files.</summary>
    IReadOnlyList<IReadOnlyList<string>> ReadFirstSheet(Stream content, UploadKind kind, int maxRows = 100_000);
}

/// <summary>Serves a stored file safely: attachment only, exact content type, sandboxed, never cached.</summary>
public static class SafeFileResults
{
    public static IResult Attachment(StoredFileInfo info, Stream content) => new AttachmentResult(info, content, inline: false);

    /// <summary>
    /// Shows a verified raster image (PNG, JPEG, WEBP) inline, for thumbnails and photo viewers. Anything else is
    /// still sent as an attachment. Same sandbox, nosniff and no-store headers.
    /// </summary>
    public static IResult InlineImage(StoredFileInfo info, Stream content) =>
        new AttachmentResult(info, content, inline: info.ContentType is "image/png" or "image/jpeg" or "image/webp");

    private sealed class AttachmentResult(StoredFileInfo info, Stream content, bool inline) : IResult
    {
        public async Task ExecuteAsync(HttpContext http)
        {
            var h = http.Response.Headers;
            h.ContentType = info.ContentType;
            var disposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue(inline ? "inline" : "attachment");
            disposition.SetHttpFileName(info.OriginalName);
            h.ContentDisposition = disposition.ToString();
            h["X-Content-Type-Options"] = "nosniff";
            h["Content-Security-Policy"] = "sandbox; default-src 'none'";
            h.CacheControl = "no-store";
            http.Response.ContentLength = info.Size;
            await using (content) await content.CopyToAsync(http.Response.Body, http.RequestAborted);
        }
    }
}
