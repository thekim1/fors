using Fors.TestKit;

namespace Fors.DataApi.Tests;

public class EndpointAccessTests(DataApiFixture fixture)
{
    [Fact]
    public async Task Every_endpoint_has_the_access_rule_in_the_list()
    {
        // With the API reference on, so that what it adds is in the list too.
        await using var published = fixture.PublishingItsContract();
        (await EndpointAccess.ChangesAsync(published.Services, TestContext.Current.CancellationToken))
            .ShouldBeEmpty("Who may call an endpoint changed. If that is intended, run this test with UPDATE_ENDPOINT_ACCESS=1 and commit EndpointAccess.txt.");
    }
}
