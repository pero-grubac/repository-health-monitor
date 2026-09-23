using System.ComponentModel.DataAnnotations;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Dtos;

public record CreatePasscodeRequest
{
    /// <summary>Who it is for, e.g. "Anna (recruiter)". Only the admin sees it.</summary>
    [Required, StringLength(PasscodeService.MaxLabelLength)]
    public string Label { get; init; } = "";

    /// <summary>How long the passcode, and every session made from it, stays valid.</summary>
    [Range(1, PasscodeService.MaxHours)]
    public int Hours { get; init; }
}

/// <summary>The only response that ever contains the plaintext code. It cannot be shown again.</summary>
public record CreatedPasscodeDto(int Id, string Label, string Code, DateTimeOffset ExpiresAt);

/// <summary>A passcode as listed for the admin. Never includes the code or its hash.</summary>
public record PasscodeDto(
    int Id,
    string Label,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt,
    int RedeemCount,
    PasscodeStatus Status);

public record RedeemPasscodeRequest
{
    [Required, StringLength(64)]
    public string Code { get; init; } = "";
}
