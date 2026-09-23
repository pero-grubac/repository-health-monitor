using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Tests.Services;

public class ReportPeriodTests
{
    private static DateTimeOffset At(int year, int month, int day, int hour = 0, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(2026, 9, 14, 0, 0)] // Monday, the very first moment of the week
    [InlineData(2026, 9, 16, 12, 30)] // Wednesday
    [InlineData(2026, 9, 20, 23, 59)] // Sunday, the last minute
    public void A_week_runs_from_monday_to_the_next_monday(int y, int m, int d, int h, int min)
    {
        var week = ReportPeriod.Containing(ReportPeriodKind.Week, At(y, m, d, h, min));

        Assert.Equal(At(2026, 9, 14), week.Start);
        Assert.Equal(At(2026, 9, 21), week.End);
    }

    [Fact]
    public void The_end_of_a_period_belongs_to_the_next_one()
    {
        var week = ReportPeriod.Containing(ReportPeriodKind.Week, At(2026, 9, 21));

        Assert.Equal(At(2026, 9, 21), week.Start);
    }

    [Fact]
    public void A_week_can_cross_a_month_and_a_year()
    {
        var week = ReportPeriod.Containing(ReportPeriodKind.Week, At(2026, 12, 31));

        Assert.Equal(At(2026, 12, 28), week.Start);
        Assert.Equal(At(2027, 1, 4), week.End);
    }

    [Theory]
    [InlineData(2026, 9, 1, 2026, 10, 1)]
    [InlineData(2026, 9, 30, 2026, 10, 1)]
    [InlineData(2026, 12, 15, 2027, 1, 1)]
    [InlineData(2028, 2, 10, 2028, 3, 1)] // leap year
    public void A_month_runs_from_the_first_to_the_first_of_the_next(int y, int m, int d, int endY, int endM, int endD)
    {
        var month = ReportPeriod.Containing(ReportPeriodKind.Month, At(y, m, d, 13));

        Assert.Equal(At(y, m, 1), month.Start);
        Assert.Equal(At(endY, endM, endD), month.End);
    }

    [Fact]
    public void Times_are_read_in_utc_whatever_the_offset()
    {
        // 23:30 on Sunday at UTC-5 is already Monday 04:30 UTC, so it is the next week.
        var instant = new DateTimeOffset(2026, 9, 20, 23, 30, 0, TimeSpan.FromHours(-5));

        var week = ReportPeriod.Containing(ReportPeriodKind.Week, instant);

        Assert.Equal(At(2026, 9, 21), week.Start);
    }

    [Theory]
    [InlineData(ReportPeriodKind.Week)]
    [InlineData(ReportPeriodKind.Month)]
    public void Previous_and_next_are_adjacent_and_never_overlap(ReportPeriodKind kind)
    {
        var period = ReportPeriod.Containing(kind, At(2026, 9, 16));

        Assert.Equal(period.Start, period.Previous.End);
        Assert.Equal(period.End, period.Next.Start);
        Assert.Equal(period, period.Previous.Next);
        Assert.Equal(period, period.Next.Previous);
    }

    [Fact]
    public void An_unknown_kind_is_refused_instead_of_becoming_a_week()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ReportPeriod.Containing((ReportPeriodKind)9, At(2026, 9, 16)));
    }
}
