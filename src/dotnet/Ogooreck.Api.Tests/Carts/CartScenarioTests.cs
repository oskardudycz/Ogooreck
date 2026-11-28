using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.Carts;

#region ApiScenario

public class CartScenarioTests: IClassFixture<ApiSpecification<Program>>
{
    private readonly ApiSpecification<Program> api;
    private readonly Guid cartId = Guid.NewGuid();
    private readonly TestStep[] cartWithTwoProducts;
    private readonly TestStep[] confirmedCart;
    private readonly CancellationToken ct =
        TestContext.Current.CancellationToken;

    public CartScenarioTests(ApiSpecification<Program> api)
    {
        this.api = api;
        cartWithTwoProducts =
        [
            AddProduct(cartId, "socks"),
            AddProduct(cartId, "shoes")
        ];
        confirmedCart = Scenario(cartWithTwoProducts,
            ConfirmCart(cartId, version: 2));
    }

    [Fact]
    public Task ConfirmingACart_ClosesIt() =>
        api.Given(cartWithTwoProducts)
            .When(ConfirmCart(cartId, version: 2))
            .Then([ExpectResponse(NoContent)], ct);

    [Fact]
    public Task RemovingAProduct_LeavesTheOtherProduct() =>
        api.Given(cartWithTwoProducts,
                RemoveProduct(cartId, "socks", version: 2))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK,
                Body(new { products = new[] { "shoes" } }))], ct);

    [Fact]
    public Task PlacingAnOrder_ForAConfirmedCart_IsAConflict() =>
        api.Given(confirmedCart)
            .When(PlaceOrder(cartId))
            .Then([ExpectError(Conflict,
                new { title = "Cart already closed" })], ct);
}

#endregion
