using Fors.AdminApi.Common;
using Fors.AdminApi.Security;

namespace Fors.AdminApi.Handbook;

/// <summary>The handbook for Help in the admin console (<see cref="HandbookBundle"/>): documentation, open to every role.</summary>
public static class HandbookEndpoints
{
    public static void MapHandbook(this RouteGroupBuilder api)
    {
        var handbook = api.MapGroup("/handbook").RequireAuthorization(AdminPolicies.AnyRole).WithTags("Handbook");

        handbook.MapGet("", (HandbookBundle bundle) => TypedResults.Ok(bundle.Index))
            .WithName("GetHandbook").WithSummary("The handbook's version and files");

        handbook.MapGet("/files/{**path}", (string path, HandbookBundle bundle, HttpContext http) =>
            {
                var file = bundle.Find(path) ?? throw NotFound.HandbookFile();
                http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
                return TypedResults.Bytes(file.Bytes, file.ContentType);
            })
            .WithName("GetHandbookFile").WithSummary("A page (Markdown) or an image of the handbook");

        // A POST, so that what people look for is in no address: not in an access log, a trace or the browser's history.
        handbook.MapPost("/search", (HandbookSearchRequest input, HandbookSearch search) => TypedResults.Ok(search.Search(input.Q)))
            .WithName("SearchHandbook").WithSummary("The handbook's sections that match some words, the best first");
    }
}
