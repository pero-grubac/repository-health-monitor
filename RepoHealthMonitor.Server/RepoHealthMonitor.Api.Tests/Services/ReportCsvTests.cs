using System.Text;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Tests.Services;

public class ReportCsvTests
{
    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("has,comma", "\"has,comma\"")]
    [InlineData("has \"quote\"", "\"has \"\"quote\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("", "")]
    public void Cells_are_quoted_only_when_they_need_it(string value, string expected) =>
        Assert.Equal(expected, ReportCsv.Cell(value));

    [Theory]
    [InlineData("=SUM(A1:A9)", "'=SUM(A1:A9)")]
    [InlineData("+1", "'+1")]
    [InlineData("-cmd", "'-cmd")]
    [InlineData("@lookup", "'@lookup")]
    [InlineData("\tTab", "'\tTab")]
    public void Text_that_a_spreadsheet_would_run_as_a_formula_is_defused(string value, string expected) =>
        Assert.Equal(expected, ReportCsv.Cell(value));

    [Fact]
    public void A_formula_that_also_needs_quoting_is_defused_first_and_then_quoted() =>
        Assert.Equal("\"'=HYPERLINK(\"\"http://x\"\",\"\"y\"\")\"", ReportCsv.Cell("=HYPERLINK(\"http://x\",\"y\")"));

    [Fact]
    public void A_formula_is_only_defused_at_the_start_of_a_cell() =>
        Assert.Equal("a=b", ReportCsv.Cell("a=b"));

    private static ReportDto Report(params ReportRepoDto[] repos) => new(
        new ReportPeriodDto(ReportPeriodKind.Week, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(7), true),
        new DateOnly(2026, 9, 7), null, 0, null, null, null,
        new ReportIssuesDto(0, 0, 0, 0), new StatusDistributionDto(0, 0, 0, 0), [], [], repos);

    private static string Text(byte[] csv) => new UTF8Encoding(false).GetString(csv, 3, csv.Length - 3);

    [Fact]
    public void The_file_starts_with_a_byte_order_mark_so_excel_reads_utf8()
    {
        var csv = ReportCsv.Write(Report());

        Assert.Equal([0xEF, 0xBB, 0xBF], csv[..3]);
    }

    [Fact]
    public void A_report_with_no_repositories_is_just_the_header()
    {
        Assert.Equal(
            "Repository,Visibility,Status,Score,Previous score,Change,Open issues,Critical issues,Last scanned\r\n",
            Text(ReportCsv.Write(Report())));
    }

    [Fact]
    public void Rows_are_written_with_invariant_formatting_and_empty_cells_for_missing_values()
    {
        var scanned = new DateTimeOffset(2026, 9, 14, 8, 5, 9, TimeSpan.FromHours(2));
        var csv = Text(ReportCsv.Write(Report(
            new ReportRepoDto(1, "devkit", Audience.Public, false, 75, 60, 15, HealthStatus.Passing, 2, 1, scanned),
            new ReportRepoDto(2, "yamb-table", Audience.Friends, false, 40, 55, -15, HealthStatus.Critical, 4, 0, null),
            new ReportRepoDto(3, "new-one", Audience.Hidden, false, null, null, null, null, 0, 0, null))));

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(4, lines.Length);
        Assert.Equal("devkit,Public,Passing,75,60,15,2,1,2026-09-14T06:05:09Z", lines[1]); // converted to UTC
        Assert.Equal("yamb-table,Friends,Critical,40,55,-15,4,0,", lines[2]); // negative numbers are not defused
        Assert.Equal("new-one,Hidden,,,,,0,0,", lines[3]);
    }

    [Fact]
    public void A_repository_name_that_looks_like_a_formula_cannot_run_in_a_spreadsheet()
    {
        var csv = Text(ReportCsv.Write(Report(
            new ReportRepoDto(1, "=1+1", Audience.Public, false, 80, null, null, HealthStatus.Passing, 0, 0, null))));

        Assert.Contains("\r\n'=1+1,Public", csv);
    }

    [Fact]
    public void A_private_repository_is_labelled_private_not_by_its_audience()
    {
        var csv = Text(ReportCsv.Write(Report(
            new ReportRepoDto(1, "secret", Audience.Hidden, true, 80, null, null, HealthStatus.Passing, 0, 0, null))));

        Assert.Contains("\r\nsecret,Private,Passing,80,", csv);
    }
}
