using System.Text.Json.Serialization;

namespace RepoHealthMonitor.Api.Services;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportPeriodKind { Week, Month }

/// <summary>
/// A calendar week (Monday to Sunday) or month, in UTC. <see cref="End"/> is exclusive, so consecutive periods
/// never share an instant. Weeks start on Monday because that is when the scheduled scan runs.
/// </summary>
public readonly record struct ReportPeriod(ReportPeriodKind Kind, DateTimeOffset Start, DateTimeOffset End)
{
    public static ReportPeriod Containing(ReportPeriodKind kind, DateTimeOffset instant)
    {
        var day = instant.UtcDateTime.Date;

        var (start, end) = kind switch
        {
            ReportPeriodKind.Week => WeekOf(day),
            ReportPeriodKind.Month => (new DateTime(day.Year, day.Month, 1), new DateTime(day.Year, day.Month, 1).AddMonths(1)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a known report period."),
        };

        return new ReportPeriod(kind, Utc(start), Utc(end));
    }

    /// <summary>The period right before this one.</summary>
    public ReportPeriod Previous => Containing(Kind, Start.AddTicks(-1));

    /// <summary>The period right after this one.</summary>
    public ReportPeriod Next => Containing(Kind, End);

    private static (DateTime Start, DateTime End) WeekOf(DateTime day)
    {
        var start = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        return (start, start.AddDays(7));
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
