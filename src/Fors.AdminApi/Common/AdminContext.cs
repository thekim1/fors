using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Security;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Common;

public sealed partial class AdminContext
{
    /// <summary>Set on a response whose change is saved but could not be announced yet; <see cref="ChangeAnnouncer"/> goes on trying.</summary>
    public const string PropagationHeader = "Fors-Change-Propagation";

    /// <summary>How long a request waits for the announcement; after that <see cref="ChangeAnnouncer"/> does it.</summary>
    private static readonly TimeSpan PublishLimit = TimeSpan.FromSeconds(1);

    private readonly IInvalidationBus _bus;
    private readonly ChangeAnnouncer _announcer;
    private readonly TimeProvider _time;
    private readonly IHttpContextAccessor _http;
    private readonly ILogger _security;
    private readonly ILogger _logger;
    private List<AuditLogEntry> _saving = [];
    private Announcement? _afterCommit;
    private ClaimsPrincipal? _system;

    public AdminContext(GatewayDbContext db, IInvalidationBus bus, ChangeAnnouncer announcer, TimeProvider time, ILoggerFactory loggers, IHttpContextAccessor http)
    {
        Db = db;
        _bus = bus;
        _announcer = announcer;
        _time = time;
        _http = http;
        _security = SecurityEvents.CreateLogger(loggers);
        _logger = loggers.CreateLogger<AdminContext>();

        // Every audit entry, however it was added (including config import), says who made it, from where and in which
        // session, and becomes an admin.change security event once it is saved. Details are not logged: they stay in the
        // audit log, where secrets are masked.
        db.SavingChanges += (_, _) =>
        {
            EditVersions.Raise(db);
            _saving = [.. db.ChangeTracker.Entries<AuditLogEntry>().Where(e => e.State == EntityState.Added).Select(e => e.Entity)];
            if (_saving.Count > 0 && _http.HttpContext is { } http)
            {
                var actor = AdminActor.Of(http);
                foreach (var entry in _saving.Where(e => e.RequestId is null))
                {
                    actor.Stamp(entry);
                }
            }
        };
        db.SavedChanges += (_, _) =>
        {
            if (_afterCommit is { } later) { later.Changes.AddRange(_saving); }
            else { LogChanges(_saving); }

            _saving = [];
        };
        db.SaveChangesFailed += (_, _) => _saving = [];
    }

    private void LogChanges(IEnumerable<AuditLogEntry> changes)
    {
        foreach (var entry in changes)
        {
            SecurityEvents.AdminChange(_security, entry.Actor, entry.Action, entry.EntityType, entry.EntityId);
        }
    }

    public GatewayDbContext Db { get; }
    public DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>The signed-in user of the current request. Every scoped query and audit entry below is for this user.</summary>
    public ClaimsPrincipal User => _http.HttpContext?.User ?? _system
        ?? throw new InvalidOperationException("AdminContext is only available while handling an HTTP request.");

    /// <summary>
    /// Lets a background job read what a gateway admin sees. Only outside a request, where there is no user whose rights this could replace.
    /// </summary>
    public void ActAsSystem() => ActAs(new Claim(ClaimTypes.Role, AdminRoles.GatewayAdmin));

    /// <summary>As <see cref="ActAsSystem"/>, with the rights of a department admin of one department: the same scoping as for a person decides what is read.</summary>
    public void ActAsDepartment(string costCenterCode) =>
        ActAs(new Claim(ClaimTypes.Role, AdminRoles.DepartmentAdmin), new Claim(AdminClaims.DepartmentCodes, costCenterCode));

    private void ActAs(params Claim[] claims)
    {
        if (_http.HttpContext is not null)
        {
            throw new InvalidOperationException("A request acts as its signed-in user.");
        }

        _system = new ClaimsPrincipal(new ClaimsIdentity(claims, "system"));
    }

    public bool IsAdmin => User.IsInRole(AdminRoles.GatewayAdmin);
    private bool IsDepartmentAdmin => User.IsInRole(AdminRoles.DepartmentAdmin);
    private bool IsTeamAdmin => User.IsInRole(AdminRoles.TeamAdmin);
    private string[] DepartmentCodes => [.. User.FindAll(AdminClaims.DepartmentCodes).Select(c => c.Value)];
    private string[] TeamCodes => [.. User.FindAll(AdminClaims.TeamCodes).Select(c => c.Value)];

    /// <summary>The user's OIDC subject, or null when the identity has none (recorded as a key's creator).</summary>
    public string? Subject => User.FindFirstValue(AdminClaims.Subject);

    /// <summary>Who made a change, as written to the audit log: the OIDC subject, else the name.</summary>
    public string Actor => Subject ?? User.Identity?.Name ?? "unknown";

    /// <summary>The user's display name or e-mail as audit entries record it, cut to what a key's <c>CreatedByName</c> holds.</summary>
    public string? ActorName => _http.HttpContext is { } http && AdminActor.Of(http).Name is { } name ? name[..Math.Min(name.Length, 200)] : null;

    public IQueryable<Department> Departments()
    {
        if (IsAdmin)
        {
            return Db.Departments;
        }

        var codes = DepartmentCodes;
        return Db.Departments.Where(d => codes.Contains(d.CostCenterCode));
    }

    public IQueryable<Team> Teams() =>
        Db.Teams.Include(t => t.Department).Where(t => Departments().Any(d => d.Id == t.DepartmentId));
    public IQueryable<VirtualKey> Keys() =>
        Db.VirtualKeys.Include(k => k.Team!).ThenInclude(t => t.Department).Include(k => k.Integration).Where(k => Teams().Any(t => t.Id == k.TeamId));

    /// <summary>
    /// Teams whose keys the user may manage: every team for a gateway admin, the teams of their departments for a department
    /// admin, the teams in their team codes for a team admin. A viewer's departments do not count, so a viewer who is also
    /// a team admin manages only their own teams.
    /// </summary>
    public IQueryable<Team> KeyTeams()
    {
        var teams = Db.Teams.Include(t => t.Department);
        if (IsAdmin)
        {
            return teams;
        }

        string[] departments = IsDepartmentAdmin ? DepartmentCodes : [];
        string[] codes = IsTeamAdmin ? TeamCodes : [];
        return teams.Where(t => departments.Contains(t.Department!.CostCenterCode) || (t.Code != null && codes.Contains(t.Code)));
    }

    /// <summary>Keys of <see cref="KeyTeams"/>: the keys the user may create, change, rotate and revoke.</summary>
    public IQueryable<VirtualKey> ManagedKeys() =>
        Db.VirtualKeys.Include(k => k.Team!).ThenInclude(t => t.Department).Include(k => k.Integration).Where(k => KeyTeams().Any(t => t.Id == k.TeamId));

    /// <summary>Teams the user may list: those of <see cref="Teams"/> (by department, for the roles that read) and of <see cref="KeyTeams"/>.</summary>
    public IQueryable<Team> VisibleTeams()
    {
        if (IsAdmin)
        {
            return Db.Teams.Include(t => t.Department);
        }

        string[] departments = IsDepartmentAdmin || User.IsInRole(AdminRoles.Viewer) ? DepartmentCodes : [];
        string[] codes = IsTeamAdmin ? TeamCodes : [];
        return Db.Teams.Include(t => t.Department).Where(t => departments.Contains(t.Department!.CostCenterCode) || (t.Code != null && codes.Contains(t.Code)));
    }

    public IQueryable<UsageRecord> Usage() =>
        Db.UsageRecords.Where(u => Departments().Any(d => d.Id == u.DepartmentId));
    public IQueryable<UsageMonthlyTotal> UsageTotals() =>
        Db.UsageMonthlyTotals.AsNoTracking().Where(t => Departments().Any(d => d.Id == t.DepartmentId));

    /// <summary>
    /// The audit entry for a change. <paramref name="before"/> and <paramref name="after"/> are snapshot records (see AuditSnapshots.cs)
    /// that never hold secrets.
    /// </summary>
    public AuditLogEntry Audit(string action, string entityType, object? id, object? before, object? after) => new()
    {
        Timestamp = Now, Actor = Actor, Action = action, EntityType = entityType, EntityId = id?.ToString(),
        Details = JsonSerializer.Serialize(new AuditDetails(before, after), AuditJson.Options),
    };

    /// <summary>Writes an audit entry without publishing a cache invalidation (for read-only actions such as revealing a key).</summary>
    public async Task AuditAsync(string action, string entityType, object id, object? details, CancellationToken ct)
    {
        StageAudit(action, entityType, id, null, details);
        await Db.SaveChangesAsync(ct);
    }

    /// <summary>Adds an audit entry to the current unit of work without saving; the next <see cref="SaveAsync(string, string, object, object?, object?, InvalidationKind, CancellationToken)"/> commits it together with the change.</summary>
    public void StageAudit(string action, string entityType, object id, object? before, object? after) =>
        Db.AuditLog.Add(Audit(action, entityType, id, before, after));

    /// <summary>
    /// 409 <see cref="EditVersions.ChangedCode"/> when the caller changed another version than the stored one; without
    /// <paramref name="expected"/> anything goes. Two that pass at the same instant are told apart when they save.
    /// </summary>
    /// <param name="entityType">With <paramref name="id"/>, the audit entries that say who changed it; null when they cannot tell.</param>
    public async Task EnsureUnchangedAsync(int current, int? expected, string? entityType, object? id, CancellationToken ct)
    {
        if (expected is null || expected == current)
        {
            return;
        }

        throw EditVersions.Changed(current, IsAdmin && entityType is not null && id?.ToString() is { } entity ? await LastChangeAsync(entityType, entity, ct) : null);
    }

    /// <summary>The latest change to what a form shows; null when an import, which does not say what it changed, came after it.</summary>
    private async Task<AuditLogEntry?> LastChangeAsync(string entityType, string id, CancellationToken ct)
    {
        string[] others = [AuditActions.Price, AuditActions.Availability, AuditActions.Acknowledge, AuditActions.Drain, AuditActions.Reveal, AuditActions.Copy, AuditActions.Circuit];
        var last = await Db.AuditLog.AsNoTracking()
            .Where(a => (a.EntityType == entityType && !others.Contains(a.Action) && (a.EntityId == id || (a.Action == AuditActions.Reorder && a.Details!.Contains(id))))
                || a.Action == AuditActions.Import)
            .OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Id).FirstOrDefaultAsync(ct);
        return last?.Action == AuditActions.Import ? null : last;
    }

    /// <summary>
    /// Saves what was read from a provider, not from an administrator. A form saved since the rows were read stands, and does not stop
    /// this: only the columns that changed are written.
    /// </summary>
    public async Task SaveObservedAsync(CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await Db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateConcurrencyException conflict) when (attempt < 5)
            {
                foreach (var entry in conflict.Entries)
                {
                    if (await entry.GetDatabaseValuesAsync(ct) is not { } stored)
                    {
                        entry.State = EntityState.Detached; // deleted meanwhile
                        continue;
                    }

                    var version = entry.Property(nameof(IVersioned.Version));
                    version.OriginalValue = version.CurrentValue = stored[nameof(IVersioned.Version)];
                }
            }
        }
    }

    /// <summary>What to tell once a transaction is committed.</summary>
    private sealed class Announcement
    {
        public List<AuditLogEntry> Changes { get; } = [];
        public HashSet<InvalidationKind> Kinds { get; } = [];
    }

    // Any constant shared by every instance ("forsname").
    private const long NamesLock = 0x666f_7273_6e61_6d65;

    /// <summary>
    /// Does <paramref name="change"/> in one transaction, alone: providers, models, routes and routing rules refer to each other by
    /// name, and what a change checks first (the name is free, exists, is not used) must still hold when it is saved. The
    /// gateways are told after the commit. The change must read what it needs itself: nothing is tracked when it starts.
    /// </summary>
    public async Task<T> ChangeNamesAsync<T>(Func<Task<T>> change, CancellationToken ct)
    {
        try
        {
            var result = await Db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                Db.ChangeTracker.Clear();
                _afterCommit = new Announcement();
                await using var transaction = await Db.Database.BeginTransactionAsync(ct);
                await Db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({NamesLock})", ct); // held until the transaction ends
                var changed = await change();
                await transaction.CommitAsync(ct);
                return changed;
            });
            var announcement = _afterCommit!;
            _afterCommit = null;
            LogChanges(announcement.Changes);
            await PublishAsync(announcement.Kinds);
            return result;
        }
        finally
        {
            _afterCommit = null;
        }
    }

    /// <summary>As above, for a change without an answer.</summary>
    public Task ChangeNamesAsync(Func<Task> change, CancellationToken ct) => ChangeNamesAsync(async () => { await change(); return true; }, ct);

    /// <summary>Saves the change and its audit entry in one transaction, then tells the gateways to reload.</summary>
    public Task SaveAsync(string action, string entityType, object id, object? before, object? after, InvalidationKind kind, CancellationToken ct) =>
        SaveAsync(action, entityType, id, before, after, [kind], ct);

    /// <summary>As above, for a change that affects more than one gateway cache (e.g. a rotated key changes keys and budgets).</summary>
    public async Task SaveAsync(string action, string entityType, object id, object? before, object? after,
        IReadOnlyCollection<InvalidationKind> kinds, CancellationToken ct)
    {
        StageAudit(action, entityType, id, before, after);
        await Db.SaveChangesAsync(ct);
        await PublishAsync(kinds);
    }

    /// <summary>
    /// Tells the gateways to reload; for changes saved elsewhere (a committed import) or caches without a database change.
    /// The change is already saved, so a bus that is down (Redis unavailable) does not fail or hold up the request: it is
    /// logged, the response carries <see cref="PropagationHeader"/>, and <see cref="ChangeAnnouncer"/> goes on trying. Nor
    /// does a caller who hangs up stop it: the change stands, so the gateways must hear of it.
    /// </summary>
    public async Task PublishAsync(IReadOnlyCollection<InvalidationKind> kinds)
    {
        if (_afterCommit is { } later)
        {
            later.Kinds.UnionWith(kinds);
            return;
        }

        // The gateways subscribe to one kind per message, so each kind is its own message. After one that failed, the rest are not tried here.
        var reachable = true;
        foreach (var kind in kinds.Distinct())
        {
            reachable = reachable && await TryPublishAsync(kind);
            if (!reachable)
            {
                _announcer.Later(kind);
                LogPublishFailed(_logger, kind);
                if (_http.HttpContext is { } http)
                {
                    http.Response.Headers[PropagationHeader] = "delayed";
                }
            }
        }
    }

    private async Task<bool> TryPublishAsync(InvalidationKind kind)
    {
        try
        {
            await _bus.PublishAsync(kind, CancellationToken.None).WaitAsync(PublishLimit, _time);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Saved change not announced to the gateways ({Kind}) yet; the admin API goes on trying")]
    private static partial void LogPublishFailed(ILogger logger, InvalidationKind kind);
}
