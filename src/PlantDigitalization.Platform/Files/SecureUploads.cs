using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlantDigitalization.Platform.Audit;
using PlantDigitalization.Platform.Contracts;
using PlantDigitalization.Platform.Data;
using PlantDigitalization.Platform.Portal;

namespace PlantDigitalization.Platform.Files;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Folder for uploaded files. Must be outside the web root; the app account needs Modify, nothing needs Execute.</summary>
    public string Root { get; set; } = "";

    /// <summary>Limits for Office files (zip containers), against zip bombs.</summary>
    public int MaxZipEntries { get; set; } = 10_000;
    public long MaxUncompressedBytes { get; set; } = 200L * 1024 * 1024;
    public int MaxCompressionRatio { get; set; } = 100;
}

/// <summary>Content checks shared by the upload service and the spreadsheet reader.</summary>
public static class FileInspector
{
    public static readonly IReadOnlyDictionary<string, UploadKind> Extensions = new Dictionary<string, UploadKind>(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = UploadKind.Pdf, [".png"] = UploadKind.Png, [".jpg"] = UploadKind.Jpeg, [".jpeg"] = UploadKind.Jpeg,
        [".webp"] = UploadKind.Webp, [".xlsx"] = UploadKind.Xlsx, [".docx"] = UploadKind.Docx, [".csv"] = UploadKind.Csv,
    };

    public static readonly IReadOnlySet<string> MacroExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { ".xlsm", ".xlsb", ".xltm", ".xlam", ".docm", ".dotm", ".pptm", ".potm", ".ppsm" };

    public static string ContentType(UploadKind kind) => kind switch
    {
        UploadKind.Pdf => "application/pdf",
        UploadKind.Png => "image/png",
        UploadKind.Jpeg => "image/jpeg",
        UploadKind.Webp => "image/webp",
        UploadKind.Xlsx => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        UploadKind.Docx => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        UploadKind.Csv => "text/csv",
        _ => "application/octet-stream",
    };

    /// <summary>A file name safe to store and to send back in Content-Disposition.</summary>
    public static string SanitizeFileName(string? name)
    {
        var file = Path.GetFileName((name ?? "").Replace('\\', '/').Split('/').Last());
        var invalid = Path.GetInvalidFileNameChars().Concat("<>:\"/\\|?*;%").ToHashSet();
        var clean = new string(file.Where(c => !char.IsControl(c) && !invalid.Contains(c)).ToArray()).Trim().Trim('.', ' ');
        while (clean.Contains("..", StringComparison.Ordinal)) clean = clean.Replace("..", ".", StringComparison.Ordinal);
        if (clean.Length > 200) clean = clean[..(200 - Path.GetExtension(clean).Length)] + Path.GetExtension(clean);
        return clean.Length == 0 ? "file" : clean;
    }

    /// <summary>Returns an error when the bytes are not what the extension claims, null when they are.</summary>
    public static string? Verify(Stream content, UploadKind kind, StorageOptions limits)
    {
        content.Position = 0;
        var head = new byte[16];
        var read = content.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        content.Position = 0;
        bool Starts(params byte[] sig) => read >= sig.Length && head.AsSpan(0, sig.Length).SequenceEqual(sig);

        switch (kind)
        {
            case UploadKind.Pdf: return Starts("%PDF-"u8.ToArray()) ? null : "The file is not a valid PDF.";
            case UploadKind.Png: return Starts(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A) ? null : "The file is not a valid PNG image.";
            case UploadKind.Jpeg: return Starts(0xFF, 0xD8, 0xFF) ? null : "The file is not a valid JPEG image.";
            case UploadKind.Webp:
                return read >= 12 && Starts("RIFF"u8.ToArray()) && head.AsSpan(8, 4).SequenceEqual("WEBP"u8) ? null : "The file is not a valid WEBP image.";
            case UploadKind.Xlsx:
            case UploadKind.Docx:
                return Starts(0x50, 0x4B, 0x03, 0x04) ? VerifyOfficeZip(content, kind, limits) : "The file is not a valid Office document.";
            case UploadKind.Csv: return VerifyText(content);
            default: return "This file type is not accepted.";
        }
    }

    private static string? VerifyOfficeZip(Stream content, UploadKind kind, StorageOptions limits)
    {
        try
        {
            using var zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count > limits.MaxZipEntries) return "The document has too many parts.";
            long total = 0;
            foreach (var e in zip.Entries)
            {
                total += e.Length;
                if (total > limits.MaxUncompressedBytes) return "The document is too large when unpacked.";
                if (e.CompressedLength > 0 && e.Length / e.CompressedLength > limits.MaxCompressionRatio) return "The document is compressed suspiciously.";
                var name = e.FullName.ToLowerInvariant();
                if (name.EndsWith("vbaproject.bin", StringComparison.Ordinal) || name.Contains("/activex/", StringComparison.Ordinal) || name.EndsWith(".bin", StringComparison.Ordinal) && name.Contains("vba", StringComparison.Ordinal))
                    return "Macro-enabled files are not accepted.";
                if (name.Contains("..", StringComparison.Ordinal) || name.StartsWith('/')) return "The document contains an unsafe path.";
            }

            var types = zip.GetEntry("[Content_Types].xml");
            if (types is null) return "The file is not a valid Office document.";
            string xml;
            using (var s = types.Open())
            using (var reader = new StreamReader(s, Encoding.UTF8))
            {
                var buffer = new char[256 * 1024];
                var n = reader.ReadBlock(buffer, 0, buffer.Length);
                xml = new string(buffer, 0, n);
            }
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 256 * 1024 };
            var contentTypes = new List<string>();
            using (var xr = XmlReader.Create(new StringReader(xml), settings))
                while (xr.Read())
                    if (xr.NodeType == XmlNodeType.Element && xr.GetAttribute("ContentType") is { } ct) contentTypes.Add(ct);

            if (contentTypes.Any(c => c.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase) || c.Contains("vbaProject", StringComparison.OrdinalIgnoreCase)))
                return "Macro-enabled files are not accepted.";
            var main = kind == UploadKind.Xlsx ? "spreadsheetml.sheet.main+xml" : "wordprocessingml.document.main+xml";
            return contentTypes.Any(c => c.EndsWith(main, StringComparison.OrdinalIgnoreCase)) ? null : "The file is not a valid " + (kind == UploadKind.Xlsx ? "Excel workbook." : "Word document.");
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException)
        {
            return "The file is damaged or not a valid Office document.";
        }
        finally { content.Position = 0; }
    }

    private static string? VerifyText(Stream content)
    {
        var buffer = new byte[64 * 1024];
        var n = content.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        content.Position = 0;
        var span = buffer.AsSpan(0, n);
        if (span.IndexOf((byte)0) >= 0) return "The file is not a text (CSV) file.";
        try { new UTF8Encoding(false, true).GetString(span[..Utf8Boundary(span)]); }
        catch (DecoderFallbackException) { return "Save the CSV as UTF-8 and upload it again."; }
        var text = Encoding.UTF8.GetString(span).TrimStart('﻿', ' ', '\t', '\r', '\n');
        return text.StartsWith('<') ? "The file looks like markup, not CSV." : null;
    }

    /// <summary>Cuts a buffer at the last complete UTF-8 character, so a multi-byte character split by the buffer is not an error.</summary>
    private static int Utf8Boundary(ReadOnlySpan<byte> s)
    {
        var i = s.Length;
        var back = 0;
        while (i > 0 && back < 4 && (s[i - 1] & 0xC0) == 0x80) { i--; back++; }
        if (i > 0 && s[i - 1] >= 0xC0) i--;
        return back == 0 && i == s.Length ? s.Length : i;
    }
}

/// <summary>The default antivirus hook: nothing scanned, recorded as such.</summary>
public sealed class NoFileScanner : IFileScanner
{
    public Task<string> ScanAsync(Stream content, string fileName, CancellationToken ct = default) => Task.FromResult(ScanStatuses.NotScanned);
}

public sealed class SecureUploadService(PlatformDbContext db, IFileScanner scanner, IAuditWriter audit, IHttpContextAccessor http,
    IOptions<StorageOptions> options, IWebHostEnvironment env, TimeProvider clock) : ISecureUploadService
{
    private string Root => string.IsNullOrWhiteSpace(options.Value.Root)
        ? Path.Combine(env.ContentRootPath, "App_Data", "files")
        : options.Value.Root;

    public async Task<UploadResult> SaveAsync(string moduleKey, IFormFile file, UploadPolicy policy, CancellationToken ct = default)
    {
        var name = FileInspector.SanitizeFileName(file.FileName);
        var ext = Path.GetExtension(name);
        var known = FileInspector.Extensions.TryGetValue(ext, out var kind);
        var error = FileInspector.MacroExtensions.Contains(ext) ? "Macro-enabled files are not accepted."
            : !known || !policy.Kinds.Contains(kind) ? $"Files of type '{ext}' are not accepted here."
            : file.Length <= 0 ? "The file is empty."
            : file.Length > policy.MaxBytes ? $"The file is larger than {policy.MaxBytes / (1024 * 1024)} MB."
            : null;
        if (error is not null) return await RejectAsync(moduleKey, name, error, ct);

        await using var buffer = new MemoryStream();
        await using (var upload = file.OpenReadStream())
        {
            // Never trust the declared length: stop reading past the limit.
            var chunk = new byte[81920];
            int n;
            while ((n = await upload.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + n > policy.MaxBytes) return await RejectAsync(moduleKey, name, $"The file is larger than {policy.MaxBytes / (1024 * 1024)} MB.", ct);
                buffer.Write(chunk, 0, n);
            }
        }

        if (FileInspector.Verify(buffer, kind, options.Value) is { } bad) return await RejectAsync(moduleKey, name, bad, ct);

        buffer.Position = 0;
        var scan = await scanner.ScanAsync(buffer, name, ct);
        if (scan == ScanStatuses.Infected) return await RejectAsync(moduleKey, name, "The file was refused by the virus scanner.", ct);

        var userId = http.HttpContext?.User.GetUserId() ?? Guid.Empty;
        var stored = new StoredFile
        {
            ModuleKey = moduleKey, OriginalName = name, StoredName = Guid.NewGuid().ToString("N"), ContentType = FileInspector.ContentType(kind),
            Size = buffer.Length, Sha256 = Convert.ToHexString(SHA256.HashData(buffer.ToArray())), ScanStatus = scan,
            UploadedBy = userId, UploadedUtc = clock.GetUtcNow().UtcDateTime,
        };

        var folder = Path.Combine(Root, moduleKey);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, stored.StoredName);
        buffer.Position = 0;
        await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await buffer.CopyToAsync(target, ct);

        db.StoredFiles.Add(stored);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(moduleKey, AuditActions.FileUploaded, "file", stored.Id.ToString(), null,
            new { stored.OriginalName, stored.ContentType, stored.Size, stored.Sha256, stored.ScanStatus }, ct);
        return new UploadResult(ToInfo(stored), null);
    }

    public async Task<(StoredFileInfo Info, Stream Content)?> OpenAsync(string moduleKey, Guid fileId, CancellationToken ct = default)
    {
        var row = await db.StoredFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fileId && f.ModuleKey == moduleKey, ct);
        if (row is null || row.ScanStatus == ScanStatuses.Infected) return null;
        var path = Path.Combine(Root, row.ModuleKey, row.StoredName);
        if (!File.Exists(path)) return null;
        return (ToInfo(row), new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
    }

    private async Task<UploadResult> RejectAsync(string moduleKey, string name, string error, CancellationToken ct)
    {
        await audit.WriteAsync(moduleKey, AuditActions.FileRejected, "file", name, null, new { reason = error }, ct);
        return new UploadResult(null, error);
    }

    private static StoredFileInfo ToInfo(StoredFile f) =>
        new(f.Id, f.ModuleKey, f.OriginalName, f.ContentType, f.Size, f.Sha256, f.ScanStatus, f.UploadedBy, f.UploadedUtc);
}

/// <summary>Reads cell values as stored. Formulas are never evaluated; only their cached results are read.</summary>
public sealed class SafeSpreadsheetReader(IOptions<StorageOptions> options) : ISafeSpreadsheetReader
{
    public IReadOnlyList<IReadOnlyList<string>> ReadFirstSheet(Stream content, UploadKind kind, int maxRows = 100_000)
    {
        using var buffer = new MemoryStream();
        content.CopyTo(buffer);
        if (FileInspector.Verify(buffer, kind, options.Value) is { } error) throw new InvalidDataException(error);
        buffer.Position = 0;
        return kind switch
        {
            UploadKind.Xlsx => ReadXlsx(buffer, maxRows),
            UploadKind.Csv => ReadCsv(buffer, maxRows),
            _ => throw new InvalidDataException("Only .xlsx and .csv can be read as a spreadsheet."),
        };
    }

    private static List<IReadOnlyList<string>> ReadXlsx(Stream s, int maxRows)
    {
        using var wb = new XLWorkbook(s);
        var ws = wb.Worksheets.FirstOrDefault();
        var rows = new List<IReadOnlyList<string>>();
        var used = ws?.RangeUsed();
        if (used is null) return rows;
        foreach (var row in used.Rows().Take(maxRows))
            rows.Add(row.Cells().Select(c => (c.HasFormula ? c.CachedValue : c.Value).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList());
        return rows;
    }

    private static List<IReadOnlyList<string>> ReadCsv(Stream s, int maxRows)
    {
        using var reader = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var rows = new List<IReadOnlyList<string>>();
        var field = new StringBuilder();
        var row = new List<string>();
        var quoted = false;
        int c;
        while ((c = reader.Read()) >= 0 && rows.Count < maxRows)
        {
            var ch = (char)c;
            if (quoted)
            {
                if (ch == '"') { if (reader.Peek() == '"') { field.Append('"'); reader.Read(); } else quoted = false; }
                else field.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { row.Add(field.ToString()); field.Clear(); }
            else if (ch == '\n') { row.Add(field.ToString().TrimEnd('\r')); field.Clear(); rows.Add(row); row = new List<string>(); }
            else field.Append(ch);
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString().TrimEnd('\r')); rows.Add(row); }
        return rows;
    }
}
