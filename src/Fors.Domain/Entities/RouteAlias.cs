namespace Fors.Domain.Entities;

/// <summary>Client-facing model alias (e.g. <c>fors/chat-standard</c>) mapping to targets with fallback.</summary>
public sealed class RouteAlias : IVersioned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public int Version { get; set; }

    public required string Name { get; set; }
    public string? Description { get; set; }
    public ModelKind Kind { get; set; }
    public bool IsEnabled { get; set; } = true;
    public List<RouteTarget> Targets { get; set; } = [];
}
