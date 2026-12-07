using System.Net.Http.Json;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Responses;

public class ResponseExpectationTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    private readonly Guid cartId = Guid.NewGuid();

    [Fact]
    public async Task ExpectingAnotherStatus_FailsShowingBothStatusesAndTheBody()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(CheckOut(cartId))
                .Then([ExpectResponse(OK)], TestContext.Current.CancellationToken));

        Assert.Contains($"When request POST /carts/{cartId}/checkout: status: expected <200 OK>, but found <201 Created>",
            error.Message);
        Assert.Contains("\"status\":\"Placed\"", error.Message);
    }

    [Fact]
    public Task ExpectingSomeOfTheBodysFields_Passes() =>
        api.Given(AddProduct(cartId, "socks"), AddProduct(cartId, "shoes"), CheckOut(cartId))
            .When(GetOrder(cartId))
            .Then([ExpectResponse(OK, Body(new { status = "Placed" }))], TestContext.Current.CancellationToken);

    [Fact]
    public Task ExpectingATopLevelListInItsOrder_Passes() =>
        api.Given(AddProduct(cartId, "a"), AddProduct(cartId, "b"))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK, Body(new { products = new[] { "a", "b" } }))], TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingATopLevelListInAnotherOrder_Fails()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "a"), AddProduct(cartId, "b"))
                .When(GetCart(cartId))
                .Then([ExpectResponse(OK, Body(new { products = new[] { "b", "a" } }))], TestContext.Current.CancellationToken));

        Assert.Contains($"When request GET /carts/{cartId}: response body", error.Message);
        Assert.Contains("$[products][0]: expected <b>, but found <a>", error.Message);
    }

    [Fact]
    public Task ExpectingANestedListInItsOrder_Passes() =>
        api.Given(AddProduct(cartId, "a"), AddProduct(cartId, "b"), CheckOut(cartId))
            .When(GetOrder(cartId))
            .Then([ExpectResponse(OK,
                Body(new { cart = new { lines = new[] { new { product = "a" }, new { product = "b" } } } }))], TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingANestedListInAnotherOrder_Fails()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "a"), AddProduct(cartId, "b"), CheckOut(cartId))
                .When(GetOrder(cartId))
                .Then([ExpectResponse(OK,
                    Body(new { cart = new { lines = new[] { new { product = "b" }, new { product = "a" } } } }))], TestContext.Current.CancellationToken));

        Assert.Contains("$[cart][lines][0][product]: expected <b>, but found <a>", error.Message);
    }

    [Fact]
    public async Task ExpectingABodyFromAnEmptyResponse_FailsSayingItIsEmpty()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(RemoveProduct(cartId, "socks", version: 1))
                .Then([ExpectResponse(NoContent, Body(new { products = Array.Empty<string>() }))], TestContext.Current.CancellationToken));

        Assert.Contains("response body is empty", error.Message);
    }

    [Fact]
    public Task ExpectingTheCartsWeakETag_Passes() =>
        api.Given(AddProduct(cartId, "socks"), AddProduct(cartId, "shoes"))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK, ETag(WeakETag(2)))], TestContext.Current.CancellationToken);

    [Fact]
    public Task ExpectingTheOrdersLocation_Passes() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([ExpectResponse(Created, Location($"/orders/{cartId}"))], TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingAFieldTheResponseLacks_FailsSayingThereIsNoSuchField()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(GetCart(cartId))
                .Then([ExpectResponse(OK, Body(new { discount = 10 }))], TestContext.Current.CancellationToken));

        Assert.Contains("$[discount]: expected <10>, but found <no such field>", error.Message);
    }

    [Fact]
    public async Task ExpectingAJsonBodyFromAnHtmlPage_FailsShowingBoth()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
                .When(Request(client => client.GetAsync($"/orders/{cartId}/status", TestContext.Current.CancellationToken)))
                .Then([ExpectResponse(OK, Body(new { status = "Placed" }))], TestContext.Current.CancellationToken));

        Assert.Contains("""{"status":"Placed"}""", error.Message);
        Assert.Contains("is not JSON: Placed", error.Message);
    }

    [Fact]
    public async Task ExpectingAnotherETag_FailsShowingBoth()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(GetCart(cartId))
                .Then([ExpectResponse(OK, ETag(WeakETag(2)))], TestContext.Current.CancellationToken));

        Assert.Contains($"When request GET /carts/{cartId}: ETag: expected <W/\"2\">, but found <W/\"1\">",
            error.Message);
    }

    [Fact]
    public async Task ExpectingAnotherLocation_FailsShowingBoth()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(CheckOut(cartId))
                .Then([ExpectResponse(Created, Location("/orders/other"))], TestContext.Current.CancellationToken));

        Assert.Contains(
            $"When request POST /carts/{cartId}/checkout: Location: expected </orders/other>, but found </orders/{cartId}>",
            error.Message);
    }

    [Fact]
    public async Task ExpectingALocationThatMatchesNoCondition_FailsShowingTheActualOne()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given()
                .When(Request(client => client.PostAsJsonAsync("/api/products",
                    new RegisterProductRequest("abc-123", "Ogooreck"), TestContext.Current.CancellationToken)))
                .Then([ExpectResponse(Created, Location(l => l.StartsWith("/carts/")))], TestContext.Current.CancellationToken));

        Assert.Contains("When request POST /api/products: Location </api/products/", error.Message);
        Assert.Contains("does not match", error.Message);
    }

    [Fact]
    public async Task ExpectingAnotherHeaderValue_FailsNamingTheHeaderAndBothValues()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "a"), AddProduct(cartId, "b"), AddProduct(cartId, "c"))
                .When(GetCart(cartId))
                .Then([ExpectResponse(OK, Headers(("X-Version", "4")))], TestContext.Current.CancellationToken));

        Assert.Contains($"When request GET /carts/{cartId}: header X-Version", error.Message);
        Assert.Contains("<4>", error.Message);
        Assert.Contains("<3>", error.Message);
    }

    [Fact]
    public Task ExpectingAContentHeader_Passes() =>
        api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(GetOrderPage(cartId))
            .Then([ExpectResponse(OK, Headers(("Content-Type", "text/html")))], TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingAMissingHeader_FailsSayingItIsMissing()
    {
        TestStep[] cartWithSocks = [AddProduct(cartId, "socks")];

        var header = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(cartWithSocks).When(GetCart(cartId))
                .Then([ExpectResponse(OK, Headers(("X-Missing", "1")))], TestContext.Current.CancellationToken));
        var location = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(cartWithSocks).When(GetCart(cartId))
                .Then([ExpectResponse(OK, Location("/carts/x"))], TestContext.Current.CancellationToken));
        var matchingLocation = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(cartWithSocks).When(GetCart(cartId))
                .Then([ExpectResponse(OK, Location(_ => true))], TestContext.Current.CancellationToken));
        var eTag = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(cartWithSocks).When(CheckOut(cartId))
                .Then([ExpectResponse(Created, ETag(WeakETag(1)))], TestContext.Current.CancellationToken));

        Assert.Contains($"When request GET /carts/{cartId}: header X-Missing: expected <1>, but found <no such header>.",
            header.Message);
        Assert.Contains(
            $"When request POST /carts/{cartId}/checkout: ETag: expected <W/\"1\">, but found <no ETag header>.",
            eTag.Message);
        Assert.Contains($"When request GET /carts/{cartId}: Location: expected </carts/x>, but found <no Location header>.",
            location.Message);
        Assert.Contains(
            $"When request GET /carts/{cartId}: expected a Location that matches the condition, but the response has no Location header.",
            matchingLocation.Message);
    }

    [Fact]
    public async Task CheckingTheResponseWithAFailingAssertion_FailsWithItsException()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(GetCart(cartId))
                .Then([ExpectResponse(OK, Satisfying(_ => Assert.Fail("boom")))], TestContext.Current.CancellationToken));

        Assert.Equal("boom", error.Message);
    }

    [Fact]
    public async Task CheckingTheResponseWithAFailingAsyncAssertion_FailsWithItsMessage()
    {
        var checkCompleted = false;

        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
                .When(GetOrder(cartId))
                .Then([ExpectResponse(OK, Satisfying(async response =>
                {
                    await Task.Yield();
                    var order = await response.Content.ReadFromJsonAsync<OrderStatusOnly>(TestContext.Current.CancellationToken);
                    checkCompleted = true;
                    Assert.Equal("Cancelled", order!.Status);
                }))], TestContext.Current.CancellationToken));

        Assert.True(checkCompleted);
        Assert.Contains("Cancelled", error.Message);
        Assert.Contains("Placed", error.Message);
    }

    [Fact]
    public async Task ExpectingAResponseFromAnAction_FailsSayingThereIsNone()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(Action(_ => Task.CompletedTask))
                .Then([ExpectResponse(OK)], TestContext.Current.CancellationToken));

        Assert.Contains(
            "When action: ExpectResponse(200 OK) needs a response, but the When step is an action, which sends no request.",
            error.Message);
    }

    [Fact]
    public Task ExpectingSomeOfTheProblemDetails_Passes() =>
        api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(AddProduct(cartId, "shoes"))
            .Then([ExpectError(Conflict, new { title = "Cart already closed" })], TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingAnotherErrorStatus_FailsShowingBoth()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
                .When(AddProduct(cartId, "shoes"))
                .Then([ExpectError(NotFound)], TestContext.Current.CancellationToken));

        Assert.Contains("409", error.Message);
        Assert.Contains("404", error.Message);
    }

    [Fact]
    public async Task ExpectingOtherProblemDetails_FailsNamingTheDifferingField()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
                .When(AddProduct(cartId, "shoes"))
                .Then([ExpectError(Conflict, new { title = "other" })], TestContext.Current.CancellationToken));

        Assert.Contains("$[title]: expected <other>, but found <Cart already closed>", error.Message);
    }

    [Fact]
    public Task ViewingThePageOfAPlacedOrder_ShowsOrderPlaced() =>
        api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(GetOrderPage(cartId))
            .Then([ExpectResponse(OK, HtmlContaining("Order placed"))], TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingAPageWithoutTextItHas_FailsNamingTheText()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
                .When(GetOrderPage(cartId))
                .Then([ExpectResponse(OK, HtmlNotContaining("Order placed"))], TestContext.Current.CancellationToken));

        Assert.Contains($"When request GET /orders/{cartId}/page: expected the HTML not to contain <Order placed>, but it does.",
            error.Message);
    }

    [Fact]
    public async Task ExpectingAPageWithTextItLacks_FailsNamingTheTextAndShowingThePage()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
                .When(GetOrderPage(cartId))
                .Then([ExpectResponse(OK, HtmlContaining("Order placed", "Order shipped"))], TestContext.Current.CancellationToken));

        Assert.Contains($"When request GET /orders/{cartId}/page: expected the HTML to contain <Order shipped>",
            error.Message);
        Assert.Contains("<h1>Order placed</h1>", error.Message);
    }

    [Fact]
    public async Task ExpectingHtmlFromAJsonResponse_FailsSayingItIsNotHtml()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(GetCart(cartId))
                .Then([ExpectResponse(OK, HtmlContaining("x"))], TestContext.Current.CancellationToken));

        Assert.Contains($"When request GET /carts/{cartId}: expected an HTML response, but the content type is",
            error.Message);
    }

    [Fact]
    public Task ExpectingARedirect_IgnoresPathParametersAndQuery() =>
        api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(GetCartOrder(cartId))
            .Then([ExpectResponse(SeeOther, RedirectsTo($"/orders/{cartId}"))], TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingARedirectElsewhere_FailsShowingTheLocation()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
                .When(GetCartOrder(cartId))
                .Then([ExpectResponse(SeeOther, RedirectsTo("/orders/other"))], TestContext.Current.CancellationToken));

        Assert.Contains(
            $"When request GET /carts/{cartId}/order: path of Location /orders/{cartId};jsessionid=1?x=1: expected </orders/other>, but found </orders/{cartId}>",
            error.Message);
    }

    [Fact]
    public async Task ExpectingARedirectFromAResponseWithoutLocation_FailsSayingThereIsNone()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(GetCart(cartId))
                .Then([ExpectResponse(OK, RedirectsTo($"/carts/{cartId}"))], TestContext.Current.CancellationToken));

        Assert.Contains(
            $"When request GET /carts/{cartId}: expected a redirect to </carts/{cartId}>, but the response has no Location header.",
            error.Message);
    }

    [Fact]
    public Task CreatingACart_RespondsWithItsServerGeneratedId() =>
        api.Given()
            .When(CreateCart())
            .Then([ExpectResponse(Created, Body(ctx => new CartCreated(ctx.CreatedId<Guid>())))], TestContext.Current.CancellationToken);

    [Fact]
    public Task ExpectingABodyBuiltFromAValueTheGivenStepCaptured_SeesTheValue()
    {
        var createdCartId = Guid.Empty;

        return api.Given(Request(async client =>
            {
                var response = await client.PostAsync("/carts", null, TestContext.Current.CancellationToken);
                createdCartId = (await response.Content.ReadFromJsonAsync<CartCreated>(TestContext.Current.CancellationToken))!.Id;
                return response;
            }))
            .When(Request((client, ctx) => client.GetAsync($"/carts/{ctx.CreatedId()}", TestContext.Current.CancellationToken)))
            .Then([ExpectResponse(OK, Body(_ => new { id = createdCartId.ToString() }))], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingABodyBuiltFromTheStepsThatDiffersFromTheResponse_FailsAtTheDifferentField()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(CreateCart())
                .When(Request((client, ctx) => client.GetAsync($"/carts/{ctx.CreatedId()}", TestContext.Current.CancellationToken)))
                .Then([ExpectResponse(OK, Body(ctx => new Cart(ctx.CreatedId(), ["socks"], CartStatus.Open, 0)))],
                    TestContext.Current.CancellationToken));

        Assert.Contains("When request GET /carts/", error.Message);
        Assert.Contains("$[products]", error.Message);
    }

    [Fact]
    public Task ViewingThePageOfACreatedCart_ShowsItsServerGeneratedId() =>
        api.Given(CreateCart())
            .When(Request((client, ctx) => client.GetAsync($"/carts/{ctx.CreatedId()}/page", TestContext.Current.CancellationToken)))
            .Then([ExpectResponse(OK, HtmlContaining(ctx => [$"Cart {ctx.CreatedId()}"]))], TestContext.Current.CancellationToken);

    [Fact]
    public Task ViewingTheSummaryOfACreatedCart_RedirectsToItsServerGeneratedId() =>
        api.Given(CreateCart())
            .When(Get(ctx => $"/carts/{ctx.CreatedId()}/summary"))
            .Then([ExpectResponse(Found, ctx => [RedirectsTo($"/carts/{ctx.CreatedId()}")])], TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingAnotherStatusWithChecksBuiltFromTheSteps_FailsOnTheStatusBeforeBuildingThem()
    {
        var built = false;

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(GetCart(cartId))
                .Then([ExpectResponse(NotFound, _ =>
                {
                    built = true;
                    return [];
                })], TestContext.Current.CancellationToken));

        Assert.Contains($"When request GET /carts/{cartId}: status: expected <404 NotFound>, but found <200 OK>.", error.Message);
        Assert.False(built);
    }

    [Fact]
    public Task RememberingACart_SetsACookieThatOutlivesTheBrowserSession() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(RememberCart(cartId))
            .Then([ExpectResponse(NoContent, SetsCookie("cart", $"cart={cartId}", "Max-Age=2592000", "HttpOnly"))],
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingACookieWithAPartItLacks_FailsNamingThePartAndShowingTheCookie()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(RememberCart(cartId))
                .Then([ExpectResponse(NoContent, SetsCookie("cart", "Secure"))], TestContext.Current.CancellationToken));

        Assert.Contains(
            $"When request POST /carts/{cartId}/remember: expected the Set-Cookie of <cart> to contain <Secure>, but it does not. Set-Cookie: cart={cartId};",
            error.Message);
    }

    [Fact]
    public async Task ExpectingACookieTheResponseDoesNotSet_FailsListingTheCookiesItSets()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(RememberCart(cartId))
                .Then([ExpectResponse(NoContent, SetsCookie("session"))], TestContext.Current.CancellationToken));

        Assert.Contains(
            $"When request POST /carts/{cartId}/remember: expected a Set-Cookie for <session>, but the response sets <cart={cartId};",
            error.Message);
    }

    [Fact]
    public async Task ExpectingACookieFromAResponseWithoutCookies_FailsSayingItSetsNone()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(GetCart(cartId))
                .Then([ExpectResponse(OK, SetsCookie("cart"))], TestContext.Current.CancellationToken));

        Assert.Contains($"When request GET /carts/{cartId}: expected a Set-Cookie for <cart>, but the response sets no cookies.",
            error.Message);
    }

    private record OrderStatusOnly(string Status);
}
