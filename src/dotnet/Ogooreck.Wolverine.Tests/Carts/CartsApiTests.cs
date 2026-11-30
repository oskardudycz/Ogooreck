using Ogooreck.API;
using Ogooreck.Wolverine.Tests.Fixtures;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Wolverine.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Wolverine.Tests.Carts;

#region WolverineCartsApiTests

public class CartsApiTests(ShopApi api): IClassFixture<ShopApi>
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct =
        TestContext.Current.CancellationToken;

    [Fact]
    public Task ViewingACart_ShowsItsProducts() =>
        api.Given(AddProduct(cartId, "socks"), AddProduct(cartId, "shoes"))
            .When(GetCart(cartId))
            .Then([
                ExpectResponse(OK,
                    Body(new { products = new[] { "socks", "shoes" } }))
            ], ct);
}

#endregion
