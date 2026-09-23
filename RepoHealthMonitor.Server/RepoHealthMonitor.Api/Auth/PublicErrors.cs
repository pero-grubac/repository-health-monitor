using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace RepoHealthMonitor.Api.Auth;

/// <summary>
/// Turns the framework's own complaints about a bad request into something safe to send back. When a body is not valid JSON, or a
/// number does not fit, ASP.NET's message names the internal .NET type it tried to build ("...converted to
/// RepoHealthMonitor.Api.Dtos.OpenPullRequestDto") and the position in the text. That tells an attacker how the code is
/// organised and helps nobody else, so those messages are replaced. The messages this app writes itself are left alone.
/// </summary>
public static partial class PublicErrors
{
    public const string Generic = "The request body is not valid.";

    /// <summary>Text that only a framework or a parser would write.</summary>
    [GeneratedRegex(@"\b(System|Microsoft|RepoHealthMonitor|Npgsql)\.[A-Za-z]|LineNumber|BytePositionInLine|Path:\s*\$|\bat\s+\S+\.\S+\(", RegexOptions.None, 250)]
    private static partial Regex Internal();

    public static string Message(string? message) =>
        string.IsNullOrWhiteSpace(message) || Internal().IsMatch(message) ? Generic : message;

    /// <summary>A JSON path such as <c>$.hours</c> becomes <c>hours</c>; the root and anything odd becomes <c>body</c>.</summary>
    public static string Key(string key)
    {
        var trimmed = key.StartsWith("$.", StringComparison.Ordinal) ? key[2..] : key;
        return trimmed is "" or "$" || trimmed.Length > 80 || !SafeKey().IsMatch(trimmed) ? "body" : trimmed;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.\[\]]+$", RegexOptions.None, 250)]
    private static partial Regex SafeKey();

    /// <summary>The 400 response for a request that failed validation or binding, with nothing internal in it.</summary>
    public static IActionResult InvalidModelState(ActionContext context)
    {
        var clean = new ModelStateDictionary();
        foreach (var (key, entry) in context.ModelState)
        {
            foreach (var error in entry.Errors)
                clean.AddModelError(Key(key), Message(error.ErrorMessage));
        }

        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateValidationProblemDetails(context.HttpContext, clean, statusCode: StatusCodes.Status400BadRequest);

        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
    }
}
