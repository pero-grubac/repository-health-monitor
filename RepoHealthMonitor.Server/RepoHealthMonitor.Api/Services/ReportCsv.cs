using System.Globalization;
using System.Text;
using RepoHealthMonitor.Api.Dtos;

namespace RepoHealthMonitor.Api.Services;

/// <summary>
/// Writes a report as CSV for spreadsheets. RFC 4180 quoting, CRLF line ends, and a UTF-8 byte order mark so Excel
/// reads non-ASCII text correctly. Text that a spreadsheet would run as a formula is defused.
/// </summary>
public static class ReportCsv
{
    private static readonly string[] Header =
        ["Repository", "Visibility", "Status", "Score", "Previous score", "Change", "Open issues", "Critical issues", "Last scanned"];

    public static byte[] Write(ReportDto report)
    {
        var text = new StringBuilder();
        text.Append(string.Join(',', Header)).Append("\r\n");

        foreach (var repo in report.Repos)
        {
            text.Append(string.Join(',',
                    Cell(repo.Name),
                    Cell(repo.IsPrivate ? "Private" : repo.Audience.ToString()),
                    Cell(repo.Status?.ToString() ?? ""),
                    Number(repo.Score),
                    Number(repo.PreviousScore),
                    Number(repo.Change),
                    Number(repo.OpenIssues),
                    Number(repo.CriticalIssues),
                    Cell(repo.LastScannedAt?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) ?? "")))
                .Append("\r\n");
        }

        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        return [.. encoding.GetPreamble(), .. encoding.GetBytes(text.ToString())];
    }

    /// <summary>A whole number, or an empty cell. Numbers are written raw: a negative one is not a formula.</summary>
    private static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    /// <summary>
    /// One text cell. A leading = + - @ tab or CR would make a spreadsheet run the cell as a formula, so it gets
    /// a leading apostrophe; then anything with a comma, quote or line break is quoted.
    /// </summary>
    public static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            value = "'" + value;

        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
