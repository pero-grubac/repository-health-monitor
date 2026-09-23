namespace RepoHealthMonitor.Api.Models;

/// <summary>
/// The one row of server-side security state. Admin sessions are signed tokens that stay valid until they expire, so signing
/// out could not end a stolen one. Every admin token carries the <see cref="AdminSessionVersion"/> it was issued under, and
/// signing out raises the number: every earlier admin token stops working at once, wherever it is.
/// </summary>
public class SecurityState
{
    public int Id { get; set; } = 1;

    /// <summary>Starts at 1. Raised whenever the admin signs out.</summary>
    public int AdminSessionVersion { get; set; } = 1;
}
