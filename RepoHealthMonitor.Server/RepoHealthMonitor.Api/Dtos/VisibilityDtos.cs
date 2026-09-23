using System.ComponentModel.DataAnnotations;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Dtos;

/// <summary>A change to one repository. Fields left out stay as they are; at least one must be given.</summary>
public record VisibilityChangeDto
{
    // The enum parser accepts "Public,Friends" and turns it into the number 3, which is no audience at all.
    [EnumDataType(typeof(Audience))]
    public Audience? Audience { get; init; }

    /// <summary>Whether the repository is scanned at all.</summary>
    public bool? IsTracked { get; init; }
}

/// <summary>The same change applied to several repositories at once, all or none.</summary>
public record BulkVisibilityChangeDto
{
    [Required, MinLength(1), MaxLength(200)]
    public List<int> Ids { get; init; } = [];

    [EnumDataType(typeof(Audience))]
    public Audience? Audience { get; init; }
    public bool? IsTracked { get; init; }
}

public record VisibilityDto(int Id, bool IsTracked, Audience Audience);

public record BulkVisibilityResult(int Updated, IReadOnlyList<VisibilityDto> Repos);
