using Fors.AdminApi.Security;

namespace Fors.AdminApi.Attention;

/// <summary>What needs a decision (see <see cref="AttentionService"/>).</summary>
public static class AttentionEndpoints
{
    public static void MapAttention(this RouteGroupBuilder api) =>
        api.MapGet("/attention", async (AttentionService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(ct)))
            .RequireAuthorization(AdminPolicies.Manage).WithTags("Operations").WithName("ListAttention")
            .WithSummary("Everything that needs a decision, most severe first; a department admin gets only their own keys and budget alerts");
}
