using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;

namespace PlantDigitalization.Platform.Configuration;

/// <summary>
/// Reads secrets (connection strings, broker password) from a file encrypted
/// with Windows DPAPI for the local machine. Only accounts on the same server
/// can decrypt it, so the file is useless if copied elsewhere. Create it with
/// the PlantDigitalization.Secrets tool. The file is optional: when it is
/// missing, secrets come from environment variables or user secrets instead.
/// </summary>
public static class ProtectedSecretsConfiguration
{
    public const string DefaultFileName = "secrets.protected.json";

    /// <summary>Extra entropy so the blob can only be opened by this product, not by any DPAPI caller.</summary>
    internal static readonly byte[] Entropy = "PlantDigitalization.Secrets.v1"u8.ToArray();

    public static IConfigurationBuilder AddProtectedSecretsFile(this IConfigurationBuilder builder, string path)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return builder;

        var json = Unprotect(File.ReadAllBytes(path));
        return builder.Add(new JsonStreamConfigurationSource { Stream = new MemoryStream(json) });
    }

    [SupportedOSPlatform("windows")]
    public static byte[] Protect(byte[] plainJson) =>
        ProtectedData.Protect(plainJson, Entropy, DataProtectionScope.LocalMachine);

    [SupportedOSPlatform("windows")]
    public static byte[] Unprotect(byte[] protectedBlob) =>
        ProtectedData.Unprotect(protectedBlob, Entropy, DataProtectionScope.LocalMachine);
}
