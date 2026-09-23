using System.ComponentModel.DataAnnotations;
using RepoHealthMonitor.Api.Fixes;

namespace RepoHealthMonitor.Api.Dtos;

/// <summary>One file of a suggested fix. For an appended file, <paramref name="Content"/> is only the text to add.</summary>
/// <param name="CanCommit">False for workflow files: they are shown to be copied, and the app never commits them.</param>
public record FixFileDto(string Path, FixAction Action, string Content, string Explanation, bool CanCommit);

/// <summary>The pull request text the app would use.</summary>
public record PullRequestDraftDto(string Title, string Body, string Branch);

/// <summary>The suggestion for an issue, ready to read and change before anything is sent to GitHub.</summary>
public record FixPreviewDto(
    bool Available,
    string? Reason,
    string Summary,
    IReadOnlyList<FixFileDto> Files,
    string? SuggestedDescription,
    PullRequestDraftDto? PullRequest,
    /// <summary>A fixes token is set, there is something to commit, and no pull request was opened for it yet.</summary>
    bool CanOpenPullRequest,
    int? PullRequestNumber,
    string? PullRequestUrl);

public record PullRequestFileEditDto
{
    [Required, StringLength(300, MinimumLength = 1)]
    public string Path { get; init; } = "";

    /// <summary>What the admin was shown: a new file, or text added to an existing one.</summary>
    [Required, EnumDataType(typeof(FixAction))]
    public FixAction? Action { get; init; }

    [Required(AllowEmptyStrings = true), StringLength(FixPullRequestService.MaxFileLength)]
    public string Content { get; init; } = "";
}

/// <summary>
/// The pull request the admin wants opened: the text they saw, possibly changed. Anything left out is the default.
/// Only files the suggestion contains are accepted.
/// </summary>
public record OpenPullRequestDto
{
    [StringLength(FixPullRequestService.MaxTitleLength, MinimumLength = 1)]
    public string? Title { get; init; }

    [StringLength(FixPullRequestService.MaxBodyLength)]
    public string? Body { get; init; }

    [MaxLength(10)]
    public List<PullRequestFileEditDto>? Files { get; init; }
}

public record PullRequestDto(int Number, string Url);
