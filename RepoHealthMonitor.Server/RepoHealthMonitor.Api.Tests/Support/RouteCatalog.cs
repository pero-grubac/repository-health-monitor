using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>One route of the running application: a method, its pattern, and what it says about who may call it.</summary>
public sealed partial record CatalogRoute(string Method, string Pattern, string? Policy, bool AllowsAnonymous, bool StatesAccess)
{
    public string Key => $"{Method} /{Pattern.TrimStart('/')}";

    public bool IsUnsafe => Method is "POST" or "PUT" or "PATCH" or "DELETE";

    /// <summary>A URL that reaches the route, with the given value in every parameter.</summary>
    public string UrlWith(string value) => "/" + ParameterRegex().Replace(Pattern.TrimStart('/'), value);

    public string Url => UrlWith("1");

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex ParameterRegex();
}

public static class RouteCatalog
{
    /// <summary>Every route of the application (the test-only ones under /test are left out), read from its own route table.</summary>
    public static IReadOnlyList<CatalogRoute> All(IServiceProvider services)
    {
        var routes = new List<CatalogRoute>();
        foreach (var endpoint in services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var pattern = endpoint.RoutePattern.RawText ?? "";
            if (pattern.StartsWith("test/", StringComparison.OrdinalIgnoreCase))
                continue;

            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
            var authorize = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            var policy = authorize.Select(a => a.Policy).FirstOrDefault(p => p is not null);
            var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;

            foreach (var method in methods)
                routes.Add(new CatalogRoute(method, pattern, policy, anonymous, StatesAccess: anonymous || authorize.Count > 0));
        }
        return routes;
    }
}
