using Microsoft.AspNetCore.Mvc;
using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.Carts;

public class CartsApiTests(ApiSpecification<Program> api)
    : IClassFixture<ApiSpecification<Program>>
{
    private readonly Guid cartId = Guid.NewGuid();

    private readonly CancellationToken ct =
        TestContext.Current.CancellationToken;

    #region ApiGetCart

    [Fact]
    public Task AddingAProduct_ShowsItInTheCart() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(GetCart(cartId))
            .Then([
                ExpectResponse(OK,
                    Body(new { products = new[] { "socks" } }),
                    ETag(WeakETag(1)))
            ], ct);

    #endregion

    #region ApiCreatedId

    [Fact]
    public Task ReadingACreatedCartByItsId_ShowsItOpen() =>
        api.Given(CreateCart())
            .When(Get(ctx => $"/carts/{ctx.CreatedId()}"))
            .Then([
                ExpectResponse(OK, Body(ctx =>
                    new Cart(ctx.CreatedId(), [], CartStatus.Open, 0)))
            ], ct);

    #endregion

    #region ApiIfMatch

    [Fact]
    public Task CheckingOutWithTheCartsVersion_PlacesTheOrder() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId, version: 1))
            .Then([ExpectResponse(Created)], ct);

    [Fact]
    public Task CheckingOutWithAnOutdatedVersion_IsRejected() =>
        api.Given(AddProduct(cartId, "socks"), AddProduct(cartId, "shoes"))
            .When(CheckOut(cartId, version: 1))
            .Then([ExpectError(PreconditionFailed)], ct);

    #endregion

    #region ApiDelete

    [Fact]
    public Task RemovingOneOfTwoProducts_TakesItOutOfTheCart() =>
        api.Given(
                AddProduct(cartId, "socks"),
                AddProduct(cartId, "shoes"),
                RemoveProduct(cartId, "socks", version: 2))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK, Body(new { products = new[] { "shoes" } }))],
                ct);

    #endregion

    #region ApiPostCreated

    [Fact]
    public Task CheckingOut_RespondsWithTheOrderAndItsLocation() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([
                ExpectResponse(Created,
                    Location($"/orders/{cartId}"),
                    Body(new { status = "Placed" }))
            ], ct);

    #endregion

    #region ApiErrors

    [Fact]
    public Task ViewingACartThatDoesNotExist_IsNotFound() =>
        api.Given()
            .When(GetCart(cartId))
            .Then([
                ExpectError(NotFound,
                    new ProblemDetails { Title = "Cart not found" })
            ], ct);

    #endregion

    #region ApiRedirectsAndHtml

    [Fact]
    public Task ViewingTheOrderOfACheckedOutCart_RedirectsToTheOrder() =>
        api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(Get($"/carts/{cartId}/order"))
            .Then([ExpectResponse(SeeOther, RedirectsTo($"/orders/{cartId}"))],
                ct);

    [Fact]
    public Task AddingTheFirstProductWithTheCartPageForm_RedirectsToTheCartPage() =>
        api.Given()
            .When(AddProductWithTheCartPageForm(cartId, "socks"))
            .Then([ExpectResponse(SeeOther, RedirectsTo($"/carts/{cartId}/page"))],
                ct);

    [Fact]
    public Task ViewingThePageOfACheckedOutCart_ShowsTheOrderPlaced() =>
        api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(Get($"/orders/{cartId}/page"))
            .Then([ExpectResponse(OK, HtmlContaining("Order placed"))], ct);

    #endregion

    #region ApiCookies

    [Fact]
    public Task OpeningACart_KeepsItInACookie() =>
        api.Given()
            .When(Post("/carts"))
            .Then([
                ExpectResponse(Created,
                    SetsCookie("cart", "Max-Age=2592000", "HttpOnly"))
            ], ct);

    [Fact]
    public Task ReturningToTheShop_ShowsTheCartFromTheCookie() =>
        api.Given(
                Post("/carts"),
                Post(ctx => $"/carts/{ctx.CreatedId()}/products",
                    new { product = "socks" }))
            .When(Get("/cart", new RequestOptions { SendCookies = true }))
            .Then([
                ExpectResponse(OK, Body(new { products = new[] { "socks" } }))
            ], ct);

    #endregion

    #region ApiEarlierResponses

    [Fact]
    public Task OpeningTheLocationOfThePlacedOrder_ShowsTheOrder() =>
        api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(Get(ctx => ctx
                .ResponsesOf(HttpMethod.Post, $"/carts/{cartId}/checkout")
                .Single().Headers.Location!.OriginalString))
            .Then([ExpectResponse(OK, Body(new { status = "Placed" }))], ct);

    #endregion

    #region ApiTrace

    [Fact]
    public Task CheckingOut_PublishesAndHandlesOrderPlaced() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([
                ExpectTrace(Span("POST /carts/{id}/checkout",
                    Span("publish OrderPlaced",
                        Span("handle OrderPlaced"))))
            ], ct);

    #endregion

    #region ApiMetric

    [Fact]
    public Task CheckingOut_CountsAWebOrder() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([
                ExpectMetric("orders.placed",
                    new Dictionary<string, string>
                    {
                        ["channel"] = "web",
                        ["cart.id"] = cartId.ToString()
                    },
                    increase: 1)
            ], ct);

    #endregion
}
