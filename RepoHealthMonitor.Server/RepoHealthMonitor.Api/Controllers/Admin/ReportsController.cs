using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/reports")]
[Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ReportsController(ReportService reports, TimeProvider clock) : ControllerBase
{
    /// <summary>Nothing older than this is worth asking for; it also keeps absurd dates out of the queries.</summary>
    private static readonly DateOnly EarliestDate = new(2020, 1, 1);

    /// <summary>The summary of a week or a month. Without <c>date</c> it is the current, unfinished period.</summary>
    /// <param name="period">Week (Monday to Sunday) or month, in UTC.</param>
    /// <param name="date">Any day inside the period wanted.</param>
    [HttpGet]
    public async Task<ActionResult<ReportDto>> Get(
        [FromQuery, EnumDataType(typeof(ReportPeriodKind))] ReportPeriodKind period = ReportPeriodKind.Week,
        [FromQuery] DateOnly? date = null,
        CancellationToken ct = default)
    {
        if (Resolve(period, date) is not { } resolved)
            return NoSuchPeriod();

        return await reports.BuildAsync(resolved, ct);
    }

    /// <summary>The per-repository table of the same report, as a CSV file for a spreadsheet.</summary>
    [HttpGet("export.csv")]
    public async Task<IActionResult> Export(
        [FromQuery, EnumDataType(typeof(ReportPeriodKind))] ReportPeriodKind period = ReportPeriodKind.Week,
        [FromQuery] DateOnly? date = null,
        CancellationToken ct = default)
    {
        if (Resolve(period, date) is not { } resolved)
            return NoSuchPeriod();

        var report = await reports.BuildAsync(resolved, ct);
        var name = $"repohealth-{period.ToString().ToLowerInvariant()}-{DateOnly.FromDateTime(resolved.Start.UtcDateTime):yyyy-MM-dd}.csv";

        return File(ReportCsv.Write(report), "text/csv; charset=utf-8", name);
    }

    /// <summary>The period asked for, or null if it is undefined, older than the first supported date, or not started yet.</summary>
    private ReportPeriod? Resolve(ReportPeriodKind kind, DateOnly? date)
    {
        var now = clock.GetUtcNow();
        var day = date ?? DateOnly.FromDateTime(now.UtcDateTime);

        if (!Enum.IsDefined(kind) || day < EarliestDate)
            return null;

        var period = ReportPeriod.Containing(kind, new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
        return period.Start <= now ? period : null;
    }

    private ActionResult NoSuchPeriod() => Problem(
        title: "No such period",
        detail: $"Give a period of week or month and a date from {EarliestDate:yyyy-MM-dd} up to today.",
        statusCode: StatusCodes.Status400BadRequest);
}
