using Npgsql;

namespace RepoHealthMonitor.Api.Data;

/// <summary>
/// Reads the database connection setting. Accepts the Npgsql form (<c>Host=...;Password=...</c>) and the URL form that Neon and
/// Render hand out (<c>postgresql://user:password@host/db?sslmode=require</c>), so pasting either one works.
/// A setting that cannot be read is refused with a message that never repeats it: it holds the database password.
/// </summary>
public static class PostgresConnection
{
    /// <exception cref="InvalidOperationException">The setting is neither form. The message does not contain the setting.</exception>
    public static NpgsqlConnectionStringBuilder Parse(string? setting)
    {
        var value = setting?.Trim() ?? "";
        try
        {
            var builder = IsUrl(value) ? FromUrl(value) : new NpgsqlConnectionStringBuilder(value);

            // Npgsql tries Kerberos (GSS) encryption first. The production image has no Kerberos library, so that attempt logs an
            // error on every start before falling back. Neither Neon nor the local database uses Kerberos, so never try it.
            builder.GssEncryptionMode = GssEncryptionMode.Disable;
            return builder;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or UriFormatException or KeyNotFoundException)
        {
            // No inner exception on purpose: Npgsql's message quotes the part it could not read, password included.
            throw new InvalidOperationException(
                "ConnectionStrings:Default could not be read. Use Host=...;Database=...;Username=...;Password=... " +
                "or a postgresql://user:password@host/database URL.");
        }
    }

    private static bool IsUrl(string value) =>
        value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase);

    private static NpgsqlConnectionStringBuilder FromUrl(string value)
    {
        var url = new Uri(value);
        var user = url.UserInfo.Split(':', 2);
        if (string.IsNullOrEmpty(url.Host) || user[0].Length == 0)
            throw new FormatException();

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = url.Host,
            Port = url.IsDefaultPort || url.Port <= 0 ? 5432 : url.Port,
            Database = Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(user[0]),
            Password = user.Length > 1 ? Uri.UnescapeDataString(user[1]) : null,
        };

        foreach (var pair in url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var name = Uri.UnescapeDataString(parts[0]).ToLowerInvariant();
            var option = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]).ToLowerInvariant() : "";

            switch (name)
            {
                case "sslmode":
                    builder.SslMode = option switch
                    {
                        "disable" => SslMode.Disable,
                        "allow" => SslMode.Allow,
                        "prefer" => SslMode.Prefer,
                        "require" => SslMode.Require,
                        "verify-ca" => SslMode.VerifyCA,
                        "verify-full" => SslMode.VerifyFull,
                        _ => throw new FormatException(),
                    };
                    break;
                case "channel_binding":
                    builder.ChannelBinding = option switch
                    {
                        "disable" => ChannelBinding.Disable,
                        "prefer" => ChannelBinding.Prefer,
                        "require" => ChannelBinding.Require,
                        _ => throw new FormatException(),
                    };
                    break;
                // Anything else (libpq-only options such as "options" or "application_name") has no effect on how we connect.
            }
        }

        return builder;
    }
}
