namespace Fors.Domain.Entities;

/// <summary>Who used what, as a usage record and a monthly total both say it, so a report can limit either the same way.</summary>
public interface IUsageOwned
{
    Guid VirtualKeyId { get; }
    Guid TeamId { get; }
    Guid DepartmentId { get; }
    string RequestedModel { get; }
    string? ProviderName { get; }
}
