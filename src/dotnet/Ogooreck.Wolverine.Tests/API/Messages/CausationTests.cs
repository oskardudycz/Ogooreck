using Ogooreck.Sample.Wolverine.Events;
using Ogooreck.Wolverine.Tests.Fixtures;
using Xunit;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Wolverine.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Wolverine.Tests.API.Messages;

public class CausationTests(AppApi api)
{
    private readonly Guid cartId = Guid.NewGuid();

    [Fact]
    public async Task ExpectCausation_PassesForAMessageCausedByAnotherWithTheSameCorrelation()
    {
        ShipOnOrderPlaced.ShipsOrdersOf(cartId);

        await api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([
                ExpectCausation(Published(new CartConfirmed(cartId, ShopApi.Now),
                    Published(new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] }),
                    Sent(new ShipOrder(cartId))))
            ], TestContext.Current.CancellationToken);
    }
}
