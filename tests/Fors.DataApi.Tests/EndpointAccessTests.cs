using Fors.TestKit;

namespace Fors.DataApi.Tests;

public class EndpointAccessTests(DataApiFixture fixture)
{
    [Fact]
    public async Task Every_endpoint_has_the_access_rule_in_the_list() =>
        (await EndpointAccess.ChangesAsync(fixture.Services, TestContext.Current.CancellationToken))
            .ShouldBeEmpty("Who may call an endpoint changed. If that is intended, run this test with UPDATE_ENDPOINT_ACCESS=1 and commit EndpointAccess.txt.");
}
