using Microsoft.Extensions.Options;

namespace Fors.Gateway.Tests;

/// <summary>Gateway options that never change.</summary>
internal sealed class StaticOptions(GatewayOptions value) : IOptionsMonitor<GatewayOptions>
{
    public GatewayOptions CurrentValue => value;
    public GatewayOptions Get(string? name) => value;
    public IDisposable? OnChange(Action<GatewayOptions, string?> listener) => null;
}
