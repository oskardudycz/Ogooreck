using Ogooreck.Sample.Wolverine.Events;
using Ogooreck.Wolverine.Tests.Fixtures;
using Xunit;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Wolverine.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Wolverine.Tests.API.Hosts;

public class SecondClassSharingAppApiTests(AppApi api): IClassFixture<AppApi>
{
    [Fact]
    public async Task AddingAProductFromOneOfTwoTestClasses_RecordsThroughTheSharedConfiguration()
    {
        var cartId = Guid.NewGuid();

        await api.Given()
            .When(AddProduct(cartId, "socks"))
            .Then([ExpectPublished(new ProductAdded(cartId, "socks", 7.5m, ShopApi.Now))],
                TestContext.Current.CancellationToken);

        Assert.Equal(1, api.ConfigurationRuns);
    }
}
