# Testing the API

[Ogooreck](../README.md) · [Business logic](business-logic.md) · **API** · [Messaging](messaging.md) · [Telemetry](telemetry.md) · [Given / When / Then](given-when-then.md) · [Agents](coding-agents.md) · [Reference](reference.md)

`ApiSpecification<Program>` starts your app in the test process with `WebApplicationFactory<Program>`, sends the requests of each step, and checks what the app did. Add these usings to your tests:

<!-- snippet: ApiUsings -->
<a id='snippet-ApiUsings'></a>
```cs
using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/API/Responses/ApiTests.cs#L2-L9' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiUsings' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The samples on this page test the shop from the [getting started](../README.md#getting-started): carts, products and orders. Most of them call the version of the shop that keeps its data in memory; the last sections use its Marten and Wolverine versions.

## Share one app

Inject `ApiSpecification<Program>` as a class fixture. It starts the app on the first step and stops it after the last test of the class. Each test then uses its own new ids, so the tests of a class, or of several classes, share the app without seeing each other's data.

When the tests need a changed host, such as other settings or a replaced service, write the setup once in a subclass, such as `ShopApi: ApiSpecification<Program>`, and pass it to the base constructor. The Marten version of the shop points the app at the test database this way:

<!-- snippet: MartenShopApi -->
<a id='snippet-MartenShopApi'></a>
```cs
public class ShopApi(PostgresDatabase database): ApiSpecification<Program>(
    factory => factory.WithWebHostBuilder(builder => builder
        .UseSetting("ConnectionStrings:Marten", database.ConnectionString)
        .UseSetting("Marten:Schema", $"shop_{Guid.NewGuid():N}")),
    spec => spec.Use(EventStore.Marten));
```
<sup><a href='/src/dotnet/Ogooreck.Marten.Tests/Fixtures/ShopApi.cs#L5-L13' title='Snippet source file'>snippet source</a> | <a href='#snippet-MartenShopApi' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Share that subclass through your test framework's fixtures: `IClassFixture`, a collection or assembly fixture, NUnit's `SetUpFixture` or MSTest's `AssemblyInitialize`. The [reference](reference.md#setting-up-the-specification) lists the other ways to start an app, including one that runs out of process.

## Write each request once

A step is a function of `HttpClient`. Write the requests of a module once, named after what they do, and reuse them in Given and When:

<!-- snippet: ApiRequests -->
<a id='snippet-ApiRequests'></a>
```cs
public static TestStep CreateCart() =>
    Post("/carts");

public static TestStep AddProduct(Guid cartId, string product) =>
    Post($"/carts/{cartId}/products", new { product });

public static TestStep AddProductWithTheCartPageForm(Guid cartId,
    string product) =>
    Post($"/carts/{cartId}/products/form",
        new FormUrlEncodedContent([new("product", product)]));

public static TestStep GetCart(Guid cartId) =>
    Get($"/carts/{cartId}");

public static TestStep CheckOut(Guid cartId) =>
    Post($"/carts/{cartId}/checkout");

public static TestStep CheckOut(Guid cartId, long version) =>
    Request(client =>
    {
        var request = new HttpRequestMessage(HttpMethod.Post,
            $"/carts/{cartId}/checkout");
        request.Headers.IfMatch.Add(
            EntityTagHeaderValue.Parse(WeakETag(version)));
        return client.SendAsync(request,
            TestContext.Current.CancellationToken);
    });

public static TestStep RemoveProduct(Guid cartId, string product,
    long version) =>
    Request(client =>
    {
        var request = new HttpRequestMessage(HttpMethod.Delete,
            $"/carts/{cartId}/products/{product}");
        request.Headers.IfMatch.Add(
            EntityTagHeaderValue.Parse(WeakETag(version)));
        return client.SendAsync(request,
            TestContext.Current.CancellationToken);
    });
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Fixtures/ShopRequests.cs#L10-L52' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiRequests' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

A request that needs headers, such as `If-Match` for an optimistic concurrency check, builds an `HttpRequestMessage`, as `CheckOut` and `RemoveProduct` do.

`Post`, `Put`, `Patch` and `Query` send their body as JSON. A body that is already an `HttpContent` goes as it is, so `AddProductWithTheCartPageForm` posts a form with `FormUrlEncodedContent`, as the shop's cart page does. A file upload works the same way, with `MultipartFormDataContent`.

## Name the state with scenarios

Most behaviour happens in a state: checking out a cart that has products, or a cart that is already checked out. Group the Given steps that build a state into an array named after it, and reuse it across tests:

<!-- snippet: ApiScenario -->
<a id='snippet-ApiScenario'></a>
```cs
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
                new { title = "Cart already closed" })], ct);
}
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartScenarioTests.cs#L9-L54' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiScenario' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`Given(scenario, more...)` adds steps for one test, and `Scenario(scenario, more...)` builds another reusable array. A scenario can mix requests with the [published messages, appended events and actions](#set-up-the-state-with-events-messages-and-time) below.

## Check the response

`ExpectResponse` checks the status and, optionally, the body and the headers. `Body` compares the fields you list and allows others, and the order and length of arrays matter:

<!-- snippet: ApiGetCart -->
<a id='snippet-ApiGetCart'></a>
```cs
[Fact]
public Task AddingAProduct_ShowsItInTheCart() =>
    api.Given(AddProduct(cartId, "socks"))
        .When(GetCart(cartId))
        .Then([
            ExpectResponse(OK,
                Body(new { products = new[] { "socks" } }),
                ETag(WeakETag(1)))
        ], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartsApiTests.cs#L17-L29' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiGetCart' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

<!-- snippet: ApiPostCreated -->
<a id='snippet-ApiPostCreated'></a>
```cs
[Fact]
public Task CheckingOut_RespondsWithTheOrderAndItsLocation() =>
    api.Given(AddProduct(cartId, "socks"))
        .When(CheckOut(cartId))
        .Then([
            ExpectResponse(Created,
                Location($"/orders/{cartId}"),
                Body(new { status = "Placed" }))
        ], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartsApiTests.cs#L74-L86' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiPostCreated' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

A request with a stale `If-Match` version gets a different answer than one with the current version:

<!-- snippet: ApiIfMatch -->
<a id='snippet-ApiIfMatch'></a>
```cs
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
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartsApiTests.cs#L44-L58' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiIfMatch' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Ogooreck doesn't follow redirects, so the test sees what the app answered:

<!-- snippet: ApiRedirectsAndHtml -->
<a id='snippet-ApiRedirectsAndHtml'></a>
```cs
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
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartsApiTests.cs#L98-L120' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiRedirectsAndHtml' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The sample shop keeps a guest's cart in a cookie: opening a cart sets it, and `GET /cart` shows the cart named in it. The first test checks the cookie that opening a cart sets. The second tests that a returning guest sees their cart, so its `GET /cart` sends the cookie back with `SendCookies = true`:

<!-- snippet: ApiCookies -->
<a id='snippet-ApiCookies'></a>
```cs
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
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartsApiTests.cs#L122-L144' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiCookies' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Ogooreck keeps the cookies that the responses of a scenario set, and sends them with each request that has `SendCookies = true`; a request without it sends none. `RequestOptions` sets what a request sends besides its path and body: its query, its headers, and with `SendCookies`, the cookies. Ogooreck sends a cookie only to the paths and domains it allows, as a browser does, and drops it after its `Max-Age` on the scenario's clock, so a test can move a fake clock 30 days ahead and see `GET /cart` return 404. To use a cookie's value in a step or a check, read `ctx.Cookies`.

`Body(expected)` serializes the expected fields with the app's response JSON settings: MVC's output formatter settings when registered, otherwise the minimal API settings. That includes string enums, naming policies and custom converters. Field names are compared using the inherited `PropertyNameCaseInsensitive` setting, including inside nested objects and arrays. `api.With(spec => spec.Json(options))` overrides these settings for that specification.

For a check that needs a typed body, use `Body<T>(check)`. It deserializes with those same settings:

<!-- snippet: ApiTypedBody -->
<a id='snippet-ApiTypedBody'></a>
```cs
[Fact]
public async Task CheckingATypedBody_UsesTheAppsStringEnums()
{
    var cartId = Guid.NewGuid();

    await api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
        .When(Get($"/orders/{cartId}"))
        .Then([
            ExpectResponse(OK, Body<Order>(order =>
            {
                Assert.Equal(cartId.ToString(), order.Id);
                Assert.Equal(OrderStatus.Placed, order.Status);
            }))
        ], TestContext.Current.CancellationToken);
}
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/API/Responses/AppJsonOptionsTests.cs#L24-L40' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiTypedBody' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

For a check on the raw HTTP response, use `Satisfying(response => ...)`. The standalone helpers `GetResultFromJson<T>()` and `ReadFromJsonAsync<T>()` use web defaults unless you pass JSON options; they cannot discover the app's settings from an `HttpResponseMessage`. Prefer the built-in body expectations to copying serializer configuration into the tests.

## Check errors

`ExpectError` checks an error status and, optionally, the problem details the client gets, field by field:

<!-- snippet: ApiErrors -->
<a id='snippet-ApiErrors'></a>
```cs
[Fact]
public Task ViewingACartThatDoesNotExist_IsNotFound() =>
    api.Given()
        .When(GetCart(cartId))
        .Then([ExpectError(NotFound, new { title = "Cart not found" })], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartsApiTests.cs#L88-L96' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiErrors' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

A Given request that fails stops the test with its step, status and body. Wrap a Given request that may fail, such as reading an order that may not exist yet, in `Attempt(...)`.

## Use an id the server created

A step that needs an id the server generated builds its path, and its body, from the step context: `Get(ctx => ...)`, `Post(ctx => ..., ctx => new ResolveIncident(ctx.CreatedId<Guid>()))`, or `Request((client, ctx) => ...)`. `ctx.CreatedId()` reads the id from the last path segment of the `Location` header of the first `201 Created` response, ignoring its query string, and `ctx.CreatedId<T>()` converts it. `Body(ctx => ...)` builds the expected body when Then checks the response, so it sees that id, and any value the test captured while Given and When ran. `Body(new { ... })` builds its object earlier, when the test defines Then. A typed record states every field, so a null field must be null in the response:

<!-- snippet: ApiCreatedId -->
<a id='snippet-ApiCreatedId'></a>
```cs
[Fact]
public Task ReadingACreatedCartByItsId_ShowsItOpen() =>
    api.Given(CreateCart())
        .When(Get(ctx => $"/carts/{ctx.CreatedId()}"))
        .Then([
            ExpectResponse(OK, Body(ctx =>
                new Cart(ctx.CreatedId(), [], CartStatus.Open, 0)))
        ], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartsApiTests.cs#L31-L42' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiCreatedId' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`ctx.Responses` holds all earlier responses, for anything else a step needs from them.

To use one of them, find it by its request. Here the Given step checks out the cart, and the When step opens the order at the `Location` the checkout answered with:

<!-- snippet: ApiEarlierResponses -->
<a id='snippet-ApiEarlierResponses'></a>
```cs
[Fact]
public Task OpeningTheLocationOfThePlacedOrder_ShowsTheOrder() =>
    api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
        .When(Get(ctx => ctx
            .ResponsesOf(HttpMethod.Post, $"/carts/{cartId}/checkout")
            .Single().Headers.Location!.OriginalString))
        .Then([ExpectResponse(OK, Body(new { status = "Placed" }))], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartsApiTests.cs#L146-L156' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiEarlierResponses' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`ctx.ResponsesOf(method, path)` returns the responses to that request in the order they arrived, and `Single()`, `First()`, `Last()` or an index picks one. When no response matches, the step fails and lists the requests the steps sent. `ctx.LastResponse` is the latest response of any request. `ctx.Steps` lists every earlier step with its requests and responses, including each attempt of `Eventually`, and the messages it published and the events it appended.

A check reads the same context through `ExpectResponse(status, ctx => [...])`, which builds its checks once the status matches. `ExpectResponse(Found, ctx => [RedirectsTo($"/carts/{ctx.CreatedId()}")])` checks a redirect to a cart the server created.

## Set up the state with events, messages and time

A Given step can also append events, publish a message or run an action. With Marten, append the events the app would have written; the projection catch-up runs after the step, so the request reads the result:

<!-- snippet: MartenAppendSetup -->
<a id='snippet-MartenAppendSetup'></a>
```cs
[Fact]
public Task AppendingProductsInGiven_ShowsThemInTheCartProjection() =>
    shop.Given(AppendToStream(cartId,
            new ProductAdded(cartId, "socks"),
            new ProductAdded(cartId, "shoes")))
        .When(GetCart(cartId))
        .Then([
            ExpectResponse(OK,
                Body(new { products = new[] { "socks", "shoes" } }))
        ], ct);

[Fact]
public Task CheckingOutAfterAppendingAProduct_AppendsOnlyItsOwnEvents() =>
    shop.Given(AppendToStream(cartId, new ProductAdded(cartId, "socks")))
        .When(CheckOut(cartId))
        .Then([
            ExpectAppended(new CartConfirmed(cartId), new OrderPlaced(cartId))
        ], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Marten.Tests/Appending/EventSetupTests.cs#L42-L63' title='Snippet source file'>snippet source</a> | <a href='#snippet-MartenAppendSetup' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

With Wolverine, publish the events as another module would; the handlers finish before the next step:

<!-- snippet: WolverinePublishSetup -->
<a id='snippet-WolverinePublishSetup'></a>
```cs
[Fact]
public Task PublishingAddedProductsInGiven_ShowsThemInTheCart() =>
    api.Given(Publish(
            new ProductAdded(cartId, "socks", 7.5m, now),
            new ProductAdded(cartId, "shoes", 49.9m, now)))
        .When(GetCart(cartId))
        .Then([
            ExpectResponse(OK,
                Body(new { products = new[] { "socks", "shoes" } }))
        ], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/Orders/OrdersApiTests.cs#L39-L52' title='Snippet source file'>snippet source</a> | <a href='#snippet-WolverinePublishSetup' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`Action(...)` runs any code between steps, such as moving a fake clock:

<!-- snippet: WolverineAction -->
<a id='snippet-WolverineAction'></a>
```cs
[Fact]
public async Task LeavingACartForADay_ExpiresIt()
{
    await using var shop = new ShopApi();

    await shop.Given(AddProduct(cartId, "socks"))
        .When(Action(_ =>
        {
            shop.AppClock.Advance(TimeSpan.FromDays(1));
            return Task.CompletedTask;
        }))
        .Then([ExpectPublished(new CartExpired(cartId))], ct);
}
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/Orders/OrdersApiTests.cs#L70-L86' title='Snippet source file'>snippet source</a> | <a href='#snippet-WolverineAction' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

[Choosing the Given](given-when-then.md#choosing-the-given) explains when to use which.

## Test a flow across several apps

When a flow crosses apps, such as one app sending a message that another app handles, give each app its own specification and run the steps of the other apps with `On(otherApp, step)`, in Given or in When:

<!-- snippet: OnAnotherApp -->
<a id='snippet-OnAnotherApp'></a>
```cs
await using var carts = new ApiSpecification<Program>();
await using var orders = new ApiSpecification<Program>();

await carts.Given(On(orders, AddProduct(cartId, "socks")))
    .When(On(orders, CheckOut(cartId)))
    .Then([ExpectResponse(Created)], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/API/Steps/StepOnAnotherAppTests.cs#L33-L40' title='Snippet source file'>snippet source</a> | <a href='#snippet-OnAnotherApp' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The test still runs once. Ogooreck starts every app the steps name, waits after each step until the catch-ups of all of them are done and no app records anything new, and counts the messages, events, traces and metrics of every app in the expectations. Don't run a second Given/When/Then on another app inside a step to set it up: that run waits only for its own app, and its spans fall outside the test's trace.

## Other test frameworks and F#

Ogooreck throws its own `AssertionException`, so it works with any test framework. The [NUnit](/src/dotnet/Ogooreck.NUnit.Tests/CartTests.cs), [MSTest](/src/dotnet/Ogooreck.MSTest.Tests/CartTests.cs) and [TUnit](/src/dotnet/Ogooreck.TUnit.Tests/CartTests.cs) samples run the same cart test.

From F#, open `Ogooreck.API.ApiSpecification` as a type:

<!-- snippet: FSharpApiTest -->
<a id='snippet-FSharpApiTest'></a>
```fs
[<Fact>]
let ``checking out, confirms the cart and places the order`` () =
    task {
        use shop = new Shop()
        let cartId = Guid.NewGuid()

        do!
            shop
                .Given(addProduct cartId "socks")
                .When(checkOut cartId)
                .Then(
                    [| ExpectResponse(HttpStatusCode.Accepted)
                       ExpectPublished(
                           CartConfirmed(cartId, now),
                           OrderPlaced(
                               cartId,
                               Total = 7.5m,
                               Products = [ "socks" ]
                           )
                       ) |],
                    TestContext.Current.CancellationToken
                )
    }
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.FSharp.Tests/CheckingOutTests.fs#L11-L35' title='Snippet source file'>snippet source</a> | <a href='#snippet-FSharpApiTest' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->
