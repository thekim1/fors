namespace Fors.Domain.Entities;

/// <summary>
/// Whether a department is emailed about its own keys and budgets, and at which addresses. Set by its department admins. Not on
/// <see cref="Department"/>, which the gateway and the Data API read: only the admin API reads the addresses.
/// </summary>
public sealed class DepartmentEmail : IVersioned
{
    public Guid DepartmentId { get; set; }

    public int Version { get; set; }

    public bool Enabled { get; set; }

    public List<string> Addresses { get; set; } = [];

    public DateTimeOffset? UpdatedAt { get; set; }

    public DateTimeOffset? LastSentAt { get; set; }

    /// <summary>Why the last email was refused for these recipients; null once one is delivered, or this is saved. A mail server that fails for everyone is on <see cref="EmailSettings"/>.</summary>
    public EmailFailure? LastFailure { get; set; }

    public DateTimeOffset? LastFailureAt { get; set; }
}
