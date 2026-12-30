using Fors.AdminApi.Budgets;

namespace Fors.AdminApi.Attention;

/// <summary><c>Critical</c>: requests fail now. <c>Warning</c>: they will, or a decision is due. <c>Notice</c>: worth a look.</summary>
public enum AttentionSeverity
{
    Notice = 0,
    Warning = 1,
    Critical = 2,
}

/// <summary>What needs attention, in the order items of the same severity are listed (docs/admin-ui.md, <i>Needs attention</i>).</summary>
public enum AttentionKind
{
    /// <summary>A provider rejects its stored credential. <c>Id</c>: the provider.</summary>
    CredentialRejected,

    /// <summary>A provider's account is out of credit. <c>Id</c>: the provider.</summary>
    OutOfCredit,

    /// <summary>A provider's circuit is open for another reason. <c>Id</c>: the provider.</summary>
    CircuitOpen,

    /// <summary>A provider no longer lists <c>Models</c>; <c>Failing</c> routes and rules have no working target because of it. <c>Id</c>: the provider.</summary>
    ModelsUnlisted,

    /// <summary>An enabled route has no working target. <c>Id</c>: the route.</summary>
    RouteFails,

    /// <summary>None of an enabled rule's targets and fallbacks works. <c>Id</c>: the rule.</summary>
    RuleFails,

    /// <summary>A budget passed a threshold and nobody has acknowledged it. <c>Id</c>: the alert.</summary>
    BudgetAlert,

    /// <summary>Email notifications are on, but the last one was not delivered; <c>Message</c>: the <see cref="Fors.Domain.EmailFailure"/>. <c>Id</c>: the department whose recipients were refused, or empty for the gateway's own.</summary>
    EmailFailing,

    /// <summary>A key expires soon. <c>Id</c>: the key; <c>Context</c>: its team; <c>CredentialKey</c>: whether only gateway admins can rotate it.</summary>
    KeyExpiring,

    /// <summary>An enabled model has a retirement date that is near or has passed. <c>Id</c>: the model; <c>Context</c>: its provider.</summary>
    ModelRetiring,

    /// <summary>The gateway ignores an enabled rule; <c>Message</c> says why. <c>Id</c>: the rule.</summary>
    RuleIgnored,

    /// <summary>An enabled rule names <c>Models</c> that do not exist, beside others that work. <c>Id</c>: the rule.</summary>
    RuleMissesModel,

    /// <summary>None of a rule's owners exists any more, so it never applies. <c>Id</c>: the rule.</summary>
    RuleNeedsOwner,

    /// <summary>The cost of a provider's enabled <c>Models</c> is not counted. <c>Id</c>: the provider.</summary>
    ModelsUnpriced,
}

/// <summary>
/// One thing to fix. <c>Kind</c> says what <c>Id</c> is and which of the other properties are set; the admin UI writes the
/// text and the link (<c>src/admin-ui/src/utils/attention.ts</c>).
/// </summary>
/// <param name="Context">The key's team or the model's provider.</param>
/// <param name="Failing">Routes and routing rules without a working target.</param>
/// <param name="CredentialKey">The key is an integration's credential key, which only gateway admins rotate and change.</param>
public sealed record AttentionItem(
    AttentionKind Kind, AttentionSeverity Severity, Guid Id, string Name, string? Context = null, string? Message = null,
    IReadOnlyList<string>? Models = null, IReadOnlyList<string>? Failing = null, DateOnly? RetiresOn = null, DateTimeOffset? ExpiresAt = null,
    AlertDto? Alert = null, bool CredentialKey = false);
