using System.Security.Cryptography;
using System.Text;

namespace RepoHealthMonitor.Api.Auth;

/// <summary>
/// Generates, normalizes and hashes friend passcodes.
/// 16 characters from a 31-character alphabet is about 79 bits of randomness, far too much to guess,
/// which is why a plain SHA-256 is enough to store them (no slow password hash needed).
/// </summary>
public static class PasscodeCodec
{
    /// <summary>No 0, O, 1, I or L: nothing that can be misread when a code is typed from a message.</summary>
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public const int Length = 16;
    private const int GroupSize = 4;

    /// <summary>A new code shown to the admin once, like <c>K7QM-2XPD-9RTA-4WNC</c>.</summary>
    public static string Generate()
    {
        var chars = new StringBuilder(Length + Length / GroupSize - 1);
        for (var i = 0; i < Length; i++)
        {
            if (i > 0 && i % GroupSize == 0) chars.Append('-');
            // GetInt32 is unbiased, unlike taking a random byte modulo the alphabet size.
            chars.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
        }
        return chars.ToString();
    }

    /// <summary>
    /// The canonical form (upper case, no spaces or dashes), or null when the input cannot be a passcode.
    /// Rejecting malformed input early keeps junk out of the database lookup.
    /// </summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;

        var normalized = new StringBuilder(Length);
        foreach (var c in input)
        {
            if (char.IsWhiteSpace(c) || c == '-') continue;
            normalized.Append(char.ToUpperInvariant(c));
            if (normalized.Length > Length) return null;
        }

        var result = normalized.ToString();
        return result.Length == Length && result.All(c => Alphabet.Contains(c)) ? result : null;
    }

    /// <summary>Hex SHA-256 of a normalized code. This is what the database stores.</summary>
    public static string Hash(string normalizedCode) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedCode)));
}
