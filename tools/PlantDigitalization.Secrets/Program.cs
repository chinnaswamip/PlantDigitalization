using System.Text.Json;
using PlantDigitalization.Platform.Configuration;

// Encrypts a JSON secrets file for this server with Windows DPAPI (machine scope).
//
//   PlantDigitalization.Secrets protect secrets.json secrets.protected.json
//   PlantDigitalization.Secrets keys secrets.protected.json
//
// Run it ON the target server: only that server can decrypt the result.
// The plain input file is deleted after a successful protect.

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("DPAPI protection is only available on Windows.");
    return 2;
}

switch (args)
{
    case ["protect", var input, var output]:
    {
        var plain = await File.ReadAllBytesAsync(input);
        using (JsonDocument.Parse(plain)) { } // refuse to protect something that is not JSON
        await File.WriteAllBytesAsync(output, ProtectedSecretsConfiguration.Protect(plain));
        File.Delete(input);
        Console.WriteLine($"Protected {output}. The plain file {input} was deleted.");
        return 0;
    }
    case ["keys", var file]:
    {
        // Lists setting names only, never values, so the output is safe to share.
        var json = ProtectedSecretsConfiguration.Unprotect(await File.ReadAllBytesAsync(file));
        using var doc = JsonDocument.Parse(json);
        void Walk(JsonElement e, string prefix)
        {
            if (e.ValueKind != JsonValueKind.Object) { Console.WriteLine(prefix); return; }
            foreach (var p in e.EnumerateObject()) Walk(p.Value, prefix.Length == 0 ? p.Name : $"{prefix}:{p.Name}");
        }
        Walk(doc.RootElement, "");
        return 0;
    }
    default:
        Console.WriteLine("Usage:\n  PlantDigitalization.Secrets protect <secrets.json> <secrets.protected.json>\n  PlantDigitalization.Secrets keys <secrets.protected.json>");
        return 1;
}
