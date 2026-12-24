namespace Fors.Domain.Entities;

/// <summary>
/// Something administrators edit in a form. Whoever saves says which version they changed, so a change made meanwhile is not
/// overwritten without them knowing.
/// </summary>
public interface IVersioned
{
    /// <summary>
    /// Raised by the admin API on every change of what the form shows, not by the gateway's or a job's own columns (when a key
    /// was used, whether a model is still listed). 0 = saved before versions existed, or not saved yet.
    /// </summary>
    int Version { get; set; }
}
