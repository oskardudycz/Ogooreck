using Microsoft.AspNetCore.Mvc;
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
    private readonly TestStep[] checkedOutCart;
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
        checkedOutCart = Scenario(cartWithTwoProducts,
            CheckOut(cartId, version: 2));
    }

    [Fact]
    public Task CheckingOutACartWithProducts_PlacesTheOrder() =>
        api.Given(cartWithTwoProducts)
            .When(CheckOut(cartId, version: 2))
            .Then([ExpectResponse(Created)], ct);

    [Fact]
    public Task RemovingOneOfTwoProducts_LeavesTheOther() =>
        api.Given(cartWithTwoProducts,
                RemoveProduct(cartId, "socks", version: 2))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK,
                Body(new { products = new[] { "shoes" } }))], ct);

    [Fact]
    public Task CheckingOutACheckedOutCart_IsAConflict() =>
        api.Given(checkedOutCart)
            .When(CheckOut(cartId))
            .Then([ExpectError(Conflict,
                new ProblemDetails { Title = "Cart already closed" })], ct);
}

#endregion
