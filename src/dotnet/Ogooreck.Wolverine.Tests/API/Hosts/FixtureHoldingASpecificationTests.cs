using Ogooreck.Sample.Wolverine.Events;
using Ogooreck.Wolverine.Tests.Fixtures;
using Xunit;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Wolverine.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Wolverine.Tests.API.Hosts;

public class FixtureHoldingASpecificationTests(ShopFixture shop): IClassFixture<ShopFixture>
{
    [Fact]
    public Task AddingAProductThroughAFixtureHoldingASpecification_RecordsItLikeASubclass()
    {
        var cartId = Guid.NewGuid();

        return shop.Spec.Given()
            .When(AddProduct(cartId, "socks"))
            .Then([ExpectPublished(new ProductAdded(cartId, "socks", 7.5m, ShopApi.Now))],
                TestContext.Current.CancellationToken);
    }
}
