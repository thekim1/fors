using Microsoft.Extensions.Hosting;
using Fors.Infrastructure;

namespace Fors.Gateway.Tests;

/// <summary>The key ring is stored unprotected only where that was chosen (docs/runbook.md).</summary>
public sealed class KeyRingProtectionTests
{
    [Theory]
    [InlineData("Production", false, true)]
    [InlineData("Production", true, true)] // cannot be waived
    [InlineData("Staging", false, true)]
    [InlineData("Prod", false, true)] // misspelt
    [InlineData("Staging", true, false)]
    [InlineData("Development", false, false)]
    [InlineData("Testing", false, false)]
    public void Without_a_certificate_an_environment_does_not_start_unless_that_is_allowed(string environment, bool waived, bool refused)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = environment });
        builder.Configuration["DataProtection:AllowUnprotectedKeys"] = waived ? "true" : null;

        if (refused)
        {
            Should.Throw<InvalidOperationException>(() => builder.AddGatewaySecurity()).Message.ShouldContain("DataProtection:CertificatePath");
        }
        else
        {
            Should.NotThrow(() => builder.AddGatewaySecurity());
        }
    }
}
