using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Fors.TestKit;

/// <summary>
/// Compares who may call each endpoint of a host with the list in <c>EndpointAccess.txt</c> beside the test, so an endpoint
/// that is added without an access rule, or whose rule changes, shows up in the pull request.
/// </summary>
public static class EndpointAccess
{
    /// <summary>The lines that differ from the list. To accept them, run the test with UPDATE_ENDPOINT_ACCESS=1 and commit the file.</summary>
    public static async Task<string[]> ChangesAsync(IServiceProvider services, CancellationToken ct, [CallerFilePath] string test = "")
    {
        var actual = Describe(services);
        var path = Path.Combine(Path.GetDirectoryName(test)!, "EndpointAccess.txt");
        if (Environment.GetEnvironmentVariable("UPDATE_ENDPOINT_ACCESS") == "1")
        {
            await File.WriteAllTextAsync(path, string.Join('\n', actual) + "\n", ct);
        }

        var expected = await File.ReadAllLinesAsync(path, ct);
        return [.. actual.Except(expected).Select(l => "now:  " + l), .. expected.Except(actual).Select(l => "list: " + l)];
    }

    /// <summary>One line per endpoint: route, methods and the policies it needs (<c>signed in</c> without a named one, <c>ANYONE</c> without any).</summary>
    private static string[] Describe(IServiceProvider services) =>
    [
        .. services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>().Select(e =>
        {
            var methods = e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
            return $"/{e.RoutePattern.RawText?.TrimStart('/')} {(methods.Count == 0 ? "ANY" : string.Join(',', methods))}: {Access(e)}";
        }).Distinct().Order(StringComparer.Ordinal),
    ];

    private static string Access(RouteEndpoint endpoint)
    {
        var rules = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        var inline = endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>();
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null || (rules.Count == 0 && inline.Count == 0))
        {
            return "ANYONE";
        }

        string[] named = [.. rules.Select(r => r.Policy).OfType<string>().Concat(inline.Select(p => string.Join(" and ", p.Requirements))).Distinct()];
        return named.Length == 0 ? "signed in" : string.Join(" + ", named);
    }
}
