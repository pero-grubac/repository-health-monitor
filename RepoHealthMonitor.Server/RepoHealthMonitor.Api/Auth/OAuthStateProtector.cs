using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace RepoHealthMonitor.Api.Auth;

/// <summary>What a login attempt remembers between leaving for GitHub and coming back.</summary>
/// <param name="State">Random value GitHub echoes back. Proves the callback belongs to a login we started.</param>
/// <param name="Verifier">PKCE secret. Only the browser that started the login knows it.</param>
public record OAuthAttempt(string State, string Verifier);

/// <summary>
/// Signs the login attempt into a short-lived cookie value, so the server needs no storage for it and it works
/// across several instances. The value is <c>payload.mac</c>: tampering, another key, or age all fail verification.
/// </summary>
public class OAuthStateProtector
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly byte[] _key;
    private readonly TimeProvider _clock;

    public OAuthStateProtector(IOptions<AuthOptions> options, TimeProvider clock)
    {
        _clock = clock;
        // A separate key derived from the signing secret, so the same bytes are never used for two purposes.
        _key = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            Encoding.UTF8.GetBytes(options.Value.Jwt.Secret),
            outputLength: 32,
            salt: null,
            info: "repohealth.oauth-attempt.v1"u8.ToArray());
    }

    /// <summary>256 bits of randomness, URL-safe. Used for both the state and the PKCE verifier.</summary>
    public static string NewToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    /// <summary>The PKCE S256 challenge sent to GitHub for a verifier we keep secret.</summary>
    public static string ChallengeFor(string verifier) =>
        WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public string Protect(OAuthAttempt attempt)
    {
        var payload = WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(new Payload(
            attempt.State, attempt.Verifier, _clock.GetUtcNow().Add(Lifetime).ToUnixTimeSeconds())));

        return $"{payload}.{Sign(payload)}";
    }

    /// <summary>The attempt, or null when the value is missing, malformed, tampered with, or older than <see cref="Lifetime"/>.</summary>
    public OAuthAttempt? Unprotect(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;

        var parts = value.Split('.');
        if (parts.Length != 2) return null;

        try
        {
            var expected = WebEncoders.Base64UrlDecode(Sign(parts[0]));
            var actual = WebEncoders.Base64UrlDecode(parts[1]);
            if (!CryptographicOperations.FixedTimeEquals(expected, actual)) return null;

            var payload = JsonSerializer.Deserialize<Payload>(WebEncoders.Base64UrlDecode(parts[0]));
            if (payload is null || payload.E <= _clock.GetUtcNow().ToUnixTimeSeconds()) return null;

            return new OAuthAttempt(payload.S, payload.V);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    private string Sign(string payload) =>
        WebEncoders.Base64UrlEncode(HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(payload)));

    private record Payload(string S, string V, long E);
}
