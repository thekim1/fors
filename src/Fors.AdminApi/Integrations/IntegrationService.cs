using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Keys;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Integrations;

/// <summary>
/// Integrations (docs/integrations.md): other systems that call the gateway for the teams they serve. Gateway admins
/// create, change and delete them; every key manager can list them to assign a key. A change publishes
/// <see cref="InvalidationKind.Keys"/>, because cached keys carry their integration and team.
/// </summary>
public sealed class IntegrationService(AdminContext ctx)
{
    public async Task<List<IntegrationDto>> ListAsync(CancellationToken ct)
    {
        var integrations = await ctx.Db.Integrations.AsNoTracking().Include(i => i.OwnerTeam!).ThenInclude(t => t.Department)
            .OrderBy(i => i.Name).ToListAsync(ct);
        var counts = await KeyCountsAsync(ct);
        var visible = await OwnersSeenAsync(ct);
        return [.. integrations.Select(i => Seen(Dto(i, counts), visible))];
    }

    public async Task<IntegrationDto> GetAsync(Guid id, CancellationToken ct)
    {
        var integration = await FindAsync(id, ct);
        return Seen(Dto(integration, await KeyCountsAsync(ct, id)), await OwnersSeenAsync(ct));
    }

    /// <summary>The teams whose integrations this user may see the owner of; null for all.</summary>
    private async Task<HashSet<Guid>?> OwnersSeenAsync(CancellationToken ct) =>
        ctx.IsAdmin ? null : [.. await ctx.VisibleTeams().Select(t => t.Id).ToListAsync(ct)];

    /// <summary>
    /// To assign a key one needs to know the integrations, not who runs them: the owner's names, and who created it, are left out for a
    /// user who does not see that team.
    /// </summary>
    private static IntegrationDto Seen(IntegrationDto integration, HashSet<Guid>? visible) => visible is null || visible.Contains(integration.OwnerTeamId)
        ? integration
        : integration with { OwnerTeamName = null, OwnerDepartmentId = null, OwnerDepartmentName = null, CreatedBy = null };

    public static IntegrationOptionsDto Options() => new(IntegrationScopes.All, [IntegrationRole.Credential, IntegrationRole.Assigned]);

    public async Task<IntegrationDto> CreateAsync(IntegrationRequest input, CancellationToken ct)
    {
        var team = await OwnerTeamAsync(input.OwnerTeamId, ct);
        var name = await UniqueNameAsync(input.Name, null, ct);
        var integration = new Integration
        {
            Name = name, Description = Clean(input.Description), OwnerTeamId = team.Id, OwnerTeam = team, IsActive = input.IsActive,
            CreatedAt = ctx.Now, CreatedBy = ctx.Subject,
        };
        ctx.Db.Integrations.Add(integration);
        await ctx.SaveAsync(AuditActions.Create, AuditEntities.Integration, integration.Id, null, IntegrationAudit.Of(integration), InvalidationKind.Keys, ct);
        return IntegrationDto.Of(integration, 0, 0);
    }

    /// <summary>
    /// Changes name, description, owner team or state. A credential key belongs to the owner team (<c>KeyService</c>),
    /// so a new owner team takes every credential key that is not revoked, a rotated one in its grace period included, in
    /// the same transaction, each audited. Revoked keys keep their history where they are, assigned keys belong to their
    /// own teams, and usage already recorded keeps the team and department it was charged to. The new owner team must be
    /// active, in an active department.
    /// </summary>
    public async Task<IntegrationDto> UpdateAsync(Guid id, IntegrationRequest input, CancellationToken ct)
    {
        var integration = await FindAsync(id, ct);
        await ctx.EnsureUnchangedAsync(integration.Version, input.Version, AuditEntities.Integration, id, ct);
        var before = IntegrationAudit.Of(integration);
        if (input.OwnerTeamId != integration.OwnerTeamId)
        {
            var team = await OwnerTeamAsync(input.OwnerTeamId, ct);
            integration.OwnerTeamId = team.Id;
            integration.OwnerTeam = team;
            var credentialKeys = await ctx.Db.VirtualKeys
                .Where(VirtualKey.NotRetired(ctx.Now)).Where(k => k.IntegrationId == id && k.IntegrationRole == IntegrationRole.Credential).ToListAsync(ct);
            foreach (var key in credentialKeys)
            {
                var keyBefore = KeyAudit.Of(key);
                key.TeamId = team.Id;
                ctx.StageAudit(AuditActions.Update, AuditEntities.VirtualKey, key.Id, keyBefore, KeyAudit.Of(key));
            }
        }

        integration.Name = await UniqueNameAsync(input.Name, id, ct);
        integration.Description = Clean(input.Description);
        integration.IsActive = input.IsActive;
        await ctx.SaveAsync(AuditActions.Update, AuditEntities.Integration, id, before, IntegrationAudit.Of(integration), InvalidationKind.Keys, ct);
        return Dto(integration, await KeyCountsAsync(ct, id));
    }

    /// <summary>Deletes an integration whose keys are all revoked; the revoked keys keep their history and lose the link.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var integration = await FindAsync(id, ct);
        if (await ctx.Db.VirtualKeys.Where(VirtualKey.NotRetired(ctx.Now)).AnyAsync(k => k.IntegrationId == id, ct))
        {
            throw new ApiFaultException(409, "The integration has keys that are not revoked and cannot be deleted. Deactivate it instead, or revoke its keys first.");
        }

        // Tracked, so the keys lose the link in the same transaction that deletes the integration.
        foreach (var key in await ctx.Db.VirtualKeys.Where(k => k.IntegrationId == id).ToListAsync(ct))
        {
            key.IntegrationId = null;
        }

        ctx.Db.Integrations.Remove(integration);
        await ctx.SaveAsync(AuditActions.Delete, AuditEntities.Integration, id, IntegrationAudit.Of(integration), null, InvalidationKind.Keys, ct);
    }

    private async Task<Integration> FindAsync(Guid id, CancellationToken ct) =>
        await ctx.Db.Integrations.Include(i => i.OwnerTeam!).ThenInclude(t => t.Department).SingleOrDefaultAsync(i => i.Id == id, ct)
        ?? throw NotFound.Integration();

    /// <summary>A new owner team. The gateway refuses the keys of an inactive team or department (owner_inactive), so it must be active.</summary>
    private async Task<Team> OwnerTeamAsync(Guid id, CancellationToken ct)
    {
        var team = await ctx.Db.Teams.Include(t => t.Department).SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw NotFound.Team();
        return team.IsActive && team.Department is not { IsActive: false } ? team : throw ApiFaultException.Validation(new Dictionary<string, string[]>
        {
            ["ownerTeamId"] = ["Choose an active team in an active department: the gateway refuses the keys of an inactive one."],
        });
    }

    private async Task<string> UniqueNameAsync(string name, Guid? id, CancellationToken ct)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            throw ApiFaultException.Validation(new Dictionary<string, string[]> { ["name"] = ["Enter a name."] });
        }

        if (await ctx.Db.Integrations.AnyAsync(i => i.Name == trimmed && i.Id != id, ct))
        {
            throw ApiFaultException.Validation(new Dictionary<string, string[]> { ["name"] = ["There is already an integration with that name."] });
        }

        return trimmed;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private async Task<Dictionary<(Guid, IntegrationRole), int>> KeyCountsAsync(CancellationToken ct, Guid? id = null) =>
        await ctx.Db.VirtualKeys.AsNoTracking()
            .Where(VirtualKey.NotRetired(ctx.Now)).Where(k => k.IntegrationId != null && (id == null || k.IntegrationId == id))
            .GroupBy(k => new { Id = k.IntegrationId!.Value, k.IntegrationRole })
            .Select(g => new { g.Key.Id, g.Key.IntegrationRole, Count = g.Count() })
            .ToDictionaryAsync(x => (x.Id, x.IntegrationRole), x => x.Count, ct);

    private static IntegrationDto Dto(Integration i, Dictionary<(Guid, IntegrationRole), int> counts) => IntegrationDto.Of(i,
        counts.GetValueOrDefault((i.Id, IntegrationRole.Credential)), counts.GetValueOrDefault((i.Id, IntegrationRole.Assigned)));
}
