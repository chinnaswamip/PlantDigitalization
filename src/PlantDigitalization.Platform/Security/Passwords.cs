using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using PlantDigitalization.Platform.Identity;

namespace PlantDigitalization.Platform.Security;

/// <summary>
/// Argon2id password hashes (OWASP: 19 MiB memory, 2 iterations, 1 lane), stored as a PHC string:
/// <c>$argon2id$v=19$m=19456,t=2,p=1$&lt;salt&gt;$&lt;hash&gt;</c>. Hashes made by the earlier PBKDF2 hasher still verify
/// and are re-hashed with Argon2id at the user's next successful sign-in.
/// </summary>
public sealed class Argon2PasswordHasher : IPasswordHasher<AppUser>
{
    public const int MemoryKib = 19 * 1024;
    public const int Iterations = 2;
    public const int Parallelism = 1;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private const string Prefix = "$argon2id$";

    private readonly PasswordHasher<AppUser> _legacy = new();

    public string HashPassword(AppUser user, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Compute(password, salt, MemoryKib, Iterations, Parallelism);
        return $"{Prefix}v=19$m={MemoryKib},t={Iterations},p={Parallelism}${B64(salt)}${B64(hash)}";
    }

    public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
    {
        if (string.IsNullOrEmpty(hashedPassword) || providedPassword is null) return PasswordVerificationResult.Failed;

        if (!hashedPassword.StartsWith(Prefix, StringComparison.Ordinal))
        {
            // PBKDF2 from before the portal. A malformed stored value is a failed check, not an error.
            PasswordVerificationResult legacy;
            try { legacy = _legacy.VerifyHashedPassword(user, hashedPassword, providedPassword); }
            catch (FormatException) { return PasswordVerificationResult.Failed; }
            return legacy == PasswordVerificationResult.Failed ? legacy : PasswordVerificationResult.SuccessRehashNeeded;
        }

        if (!TryParse(hashedPassword, out var m, out var t, out var p, out var salt, out var expected)) return PasswordVerificationResult.Failed;
        var actual = Compute(providedPassword, salt, m, t, p, expected.Length);
        if (!CryptographicOperations.FixedTimeEquals(actual, expected)) return PasswordVerificationResult.Failed;

        return m < MemoryKib || t < Iterations ? PasswordVerificationResult.SuccessRehashNeeded : PasswordVerificationResult.Success;
    }

    private static byte[] Compute(string password, byte[] salt, int memoryKib, int iterations, int parallelism, int length = HashBytes)
    {
        using var argon = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt, MemorySize = memoryKib, Iterations = iterations, DegreeOfParallelism = parallelism,
        };
        return argon.GetBytes(length);
    }

    private static bool TryParse(string phc, out int m, out int t, out int p, out byte[] salt, out byte[] hash)
    {
        m = t = p = 0; salt = hash = Array.Empty<byte>();
        // "", "argon2id", "v=19", "m=..,t=..,p=..", salt, hash
        var parts = phc.Split('$');
        if (parts.Length != 6 || parts[2] != "v=19") return false;
        foreach (var kv in parts[3].Split(','))
        {
            var pair = kv.Split('=');
            if (pair.Length != 2 || !int.TryParse(pair[1], out var v) || v <= 0) return false;
            switch (pair[0]) { case "m": m = v; break; case "t": t = v; break; case "p": p = v; break; default: return false; }
        }
        if (m == 0 || t == 0 || p == 0 || m > 1024 * 1024 || t > 20 || p > 16) return false;
        try { salt = FromB64(parts[4]); hash = FromB64(parts[5]); }
        catch (FormatException) { return false; }
        return salt.Length >= 8 && hash.Length >= 16;
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=');

    private static byte[] FromB64(string s) => Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
}

/// <summary>
/// ASVS 2.1 password rules on top of Identity's minimum length: at most 128 characters, not a common or
/// breached password, and not the user name. No composition rules.
/// </summary>
public sealed class PasswordPolicyValidator : IPasswordValidator<AppUser>
{
    public const int MinLength = 12;
    public const int MaxLength = 128;

    private static readonly Lazy<HashSet<string>> Common = new(LoadCommon);

    public Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user, string? password)
    {
        var errors = new List<IdentityError>();
        password ??= "";
        if (password.Length > MaxLength)
            errors.Add(new IdentityError { Code = "PasswordTooLong", Description = $"Use at most {MaxLength} characters." });
        if (IsCommon(password))
            errors.Add(new IdentityError { Code = "PasswordTooCommon", Description = "This password is too common. Choose a longer phrase that is not easy to guess." });
        if (!string.IsNullOrEmpty(user.UserName) && user.UserName.Length >= 3 &&
            password.Contains(user.UserName, StringComparison.OrdinalIgnoreCase))
            errors.Add(new IdentityError { Code = "PasswordContainsUserName", Description = "The password must not contain the user name." });
        return Task.FromResult(errors.Count == 0 ? IdentityResult.Success : IdentityResult.Failed(errors.ToArray()));
    }

    public static bool IsCommon(string password)
    {
        var p = password.Trim().ToLowerInvariant();
        if (Common.Value.Contains(p)) return true;
        // "password12345", "qwerty123456!", "aaaaaaaaaaaa": a common word padded with digits, or one repeated character.
        var core = p.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '!', '@', '#', '.', '*');
        return (core.Length >= 4 && Common.Value.Contains(core)) || p.Distinct().Count() <= 2;
    }

    private static HashSet<string> LoadCommon()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PlantDigitalization.Platform.Security.common-passwords.txt");
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (stream is null) return set;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
            if (line.Trim() is { Length: > 0 } word && !word.StartsWith('#')) set.Add(word.ToLowerInvariant());
        return set;
    }
}
