using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Steps;

public class HttpMethodStepTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    private static readonly object ConfirmedCart = new { status = CartStatus.Confirmed };
    private const string ConfirmedCartJson = """{"status":"Confirmed"}""";

    public static TheoryData<string, TestStep> RequestsWithABody => new()
    {
        { "POST", Post("/requests", ConfirmedCart) },
        { "PUT", Put("/requests", ConfirmedCart) },
        { "PATCH", Patch("/requests", ConfirmedCart) },
        { "QUERY", Query("/requests", ConfirmedCart) }
    };

    [Theory]
    [MemberData(nameof(RequestsWithABody))]
    public Task SendingABody_SendsItAsJsonWithTheAppsJsonOptions(string method, TestStep request) =>
        api.Given()
            .When(request)
            .Then([ExpectResponse(OK, Body(new SentRequest(method, "/requests", ConfirmedCartJson)))],
                TestContext.Current.CancellationToken);

    public static TheoryData<string, TestStep> RequestsWithoutABody => new()
    {
        { "GET", Get("/requests") },
        { "HEAD", Head("/requests") },
        { "POST", Post("/requests") },
        { "PUT", Put("/requests") },
        { "PATCH", Patch("/requests") },
        { "QUERY", Query("/requests") },
        { "DELETE", Delete("/requests") }
    };

    [Theory]
    [MemberData(nameof(RequestsWithoutABody))]
    public Task SendingARequestWithoutABody_SendsTheMethodAlone(string method, TestStep request) =>
        api.Given()
            .When(request)
            .Then([ExpectResponse(OK, Headers(("X-Method", method)))], TestContext.Current.CancellationToken);

    public static TheoryData<string, TestStep, string> RequestsToTheCreatedCart => new()
    {
        { "GET", Get(ctx => $"/requests/{ctx.CreatedId()}"), "" },
        { "POST", Post(ctx => $"/requests/{ctx.CreatedId()}", ConfirmedCart), ConfirmedCartJson },
        { "PUT", Put(ctx => $"/requests/{ctx.CreatedId()}", ConfirmedCart), ConfirmedCartJson },
        { "PATCH", Patch(ctx => $"/requests/{ctx.CreatedId()}", ConfirmedCart), ConfirmedCartJson },
        { "QUERY", Query(ctx => $"/requests/{ctx.CreatedId()}", ConfirmedCart), ConfirmedCartJson },
        { "DELETE", Delete(ctx => $"/requests/{ctx.CreatedId()}"), "" }
    };

    [Theory]
    [MemberData(nameof(RequestsToTheCreatedCart))]
    public Task SendingARequestToAPathBuiltFromTheCreatedId_ReachesThatPath(string method, TestStep request, string body) =>
        api.Given(Post("/carts"))
            .When(request)
            .Then([ExpectResponse(OK, Body(ctx => new SentRequest(method, $"/requests/{ctx.CreatedId()}", body)))],
                TestContext.Current.CancellationToken);

    [Fact]
    public Task SendingAHeadRequestToAPathBuiltFromTheCreatedId_ReachesTheAppAsHead() =>
        api.Given(Post("/carts"))
            .When(Head(ctx => $"/requests/{ctx.CreatedId()}"))
            .Then([ExpectResponse(OK, Headers(("X-Method", "HEAD")))], TestContext.Current.CancellationToken);

    public static TheoryData<string, TestStep> RequestsWithABodyBuiltFromTheCreatedId => new()
    {
        { "POST", Post(ctx => $"/requests/{ctx.CreatedId()}", ctx => new { cartId = ctx.CreatedId() }) },
        { "PUT", Put(ctx => $"/requests/{ctx.CreatedId()}", ctx => new { cartId = ctx.CreatedId() }) },
        { "PATCH", Patch(ctx => $"/requests/{ctx.CreatedId()}", ctx => new { cartId = ctx.CreatedId() }) },
        { "QUERY", Query(ctx => $"/requests/{ctx.CreatedId()}", ctx => new { cartId = ctx.CreatedId() }) }
    };

    [Theory]
    [MemberData(nameof(RequestsWithABodyBuiltFromTheCreatedId))]
    public Task SendingABodyBuiltFromTheCreatedId_SendsTheCreatedIdInTheBody(string method, TestStep request) =>
        api.Given(Post("/carts"))
            .When(request)
            .Then([
                ExpectResponse(OK, Body(ctx => new SentRequest(method, $"/requests/{ctx.CreatedId()}",
                    $$"""{"cartId":"{{ctx.CreatedId()}}"}""")))
            ], TestContext.Current.CancellationToken);

    [Fact]
    public Task SendingABodyBuiltFromTheCreatedIdWithHeaders_SendsBoth() =>
        api.Given(Post("/carts"))
            .When(Post(ctx => $"/requests/{ctx.CreatedId()}", ctx => new { cartId = ctx.CreatedId() },
                new() { Headers = [("X-Tenant", "acme")] }))
            .Then([
                ExpectResponse(OK, Headers(("Echo-X-Tenant", "acme")), Body(ctx => new SentRequest("POST",
                    $"/requests/{ctx.CreatedId()}", $$"""{"cartId":"{{ctx.CreatedId()}}"}""")))
            ], TestContext.Current.CancellationToken);

    public static TheoryData<TestStep> RequestsWithQueryParameters => new()
    {
        Get("/requests", new() { Query = new { filter = "socks", page = 2 } }),
        Head("/requests", new() { Query = new { filter = "socks", page = 2 } }),
        Delete("/requests", new() { Query = new { filter = "socks", page = 2 } }),
        Post("/requests", ConfirmedCart, new() { Query = new { filter = "socks", page = 2 } }),
        Put("/requests", ConfirmedCart, new() { Query = new { filter = "socks", page = 2 } }),
        Patch("/requests", ConfirmedCart, new() { Query = new { filter = "socks", page = 2 } }),
        Query("/requests", ConfirmedCart, new() { Query = new { filter = "socks", page = 2 } })
    };

    [Theory]
    [MemberData(nameof(RequestsWithQueryParameters))]
    public Task SendingQueryParameters_AddsThemToThePath(TestStep request) =>
        api.Given()
            .When(request)
            .Then([ExpectResponse(OK, Headers(("X-Query", "?filter=socks&page=2")))], TestContext.Current.CancellationToken);

    [Fact]
    public Task SendingQueryParametersToAPathWithAQuery_AddsThemAfterIt() =>
        api.Given()
            .When(Get("/requests?sort=name", new() { Query = new { page = 2 } }))
            .Then([ExpectResponse(OK, Headers(("X-Query", "?sort=name&page=2")))], TestContext.Current.CancellationToken);

    [Fact]
    public Task SendingQueryParameters_EscapesValuesRepeatsListsAndLeavesOutNulls() =>
        api.Given()
            .When(Get("/requests", new() { Query = new { filter = "socks & shoes", category = (string?)null, tag = new[] { "red", "blue" } } }))
            .Then([ExpectResponse(OK, Headers(("X-Query", "?filter=socks%20%26%20shoes&tag=red&tag=blue")))],
                TestContext.Current.CancellationToken);

    [Fact]
    public Task SendingQueryParametersFromADictionary_AddsEachEntry() =>
        api.Given()
            .When(Get("/requests", new() { Query = new Dictionary<string, object?> { ["page"] = 2, ["confirmed"] = true, ["archived"] = false } }))
            .Then([ExpectResponse(OK, Headers(("X-Query", "?page=2&confirmed=true&archived=false")))], TestContext.Current.CancellationToken);

    [Fact]
    public Task SendingDatesAsQueryParameters_SendsThemInTheRoundTripFormat() =>
        api.Given()
            .When(Get("/requests", new()
            {
                Query = new
                {
                    from = new DateTime(2026, 12, 2, 13, 0, 0, DateTimeKind.Utc),
                    to = new DateTimeOffset(2026, 12, 3, 13, 0, 0, TimeSpan.FromHours(1))
                }
            }))
            .Then([ExpectResponse(OK, Headers(("X-Query", "?from=2026-12-02T13%3A00%3A00.0000000Z&to=2026-12-03T13%3A00%3A00.0000000%2B01%3A00")))],
                TestContext.Current.CancellationToken);

    public static TheoryData<TestStep> RequestsWithHeaders => new()
    {
        Get("/requests", new() { Headers = [("If-None-Match", "\"1\""), ("X-Tenant", "acme")] }),
        Head("/requests", new() { Headers = [("If-None-Match", "\"1\""), ("X-Tenant", "acme")] }),
        Delete("/requests", new() { Headers = [("If-None-Match", "\"1\""), ("X-Tenant", "acme")] }),
        Post("/requests", ConfirmedCart, new() { Headers = [("If-None-Match", "\"1\""), ("X-Tenant", "acme")] }),
        Put("/requests", ConfirmedCart, new() { Headers = [("If-None-Match", "\"1\""), ("X-Tenant", "acme")] }),
        Patch("/requests", ConfirmedCart, new() { Headers = [("If-None-Match", "\"1\""), ("X-Tenant", "acme")] }),
        Query("/requests", ConfirmedCart, new() { Headers = [("If-None-Match", "\"1\""), ("X-Tenant", "acme")] })
    };

    [Theory]
    [MemberData(nameof(RequestsWithHeaders))]
    public Task SendingHeaders_SendsEachOfThem(TestStep request) =>
        api.Given()
            .When(request)
            .Then([ExpectResponse(OK, Headers(("Echo-If-None-Match", "\"1\""), ("Echo-X-Tenant", "acme")))],
                TestContext.Current.CancellationToken);

    public static TheoryData<string, TestStep> RequestsWithOptionsAndNoBody => new()
    {
        { "POST", Post("/requests", new() { Headers = [("X-Tenant", "acme")] }) },
        { "PUT", Put("/requests", new() { Headers = [("X-Tenant", "acme")] }) },
        { "PATCH", Patch("/requests", new() { Headers = [("X-Tenant", "acme")] }) },
        { "QUERY", Query("/requests", new() { Headers = [("X-Tenant", "acme")] }) },
        { "POST", Post(_ => "/requests", new() { Headers = [("X-Tenant", "acme")] }) },
        { "PUT", Put(_ => "/requests", new() { Headers = [("X-Tenant", "acme")] }) },
        { "PATCH", Patch(_ => "/requests", new() { Headers = [("X-Tenant", "acme")] }) },
        { "QUERY", Query(_ => "/requests", new() { Headers = [("X-Tenant", "acme")] }) }
    };

    [Theory]
    [MemberData(nameof(RequestsWithOptionsAndNoBody))]
    public Task SendingOptionsWithoutABody_SendsThemWithoutABody(string method, TestStep request) =>
        api.Given()
            .When(request)
            .Then([ExpectResponse(OK, Headers(("Echo-X-Tenant", "acme")), Body(new SentRequest(method, "/requests", "")))],
                TestContext.Current.CancellationToken);

    [Fact]
    public Task SendingABodyWithAContentTypeHeader_SendsTheBodyWithThatContentType() =>
        api.Given()
            .When(Patch("/requests", ConfirmedCart, new() { Headers = [("Content-Type", "application/merge-patch+json")] }))
            .Then([
                ExpectResponse(OK,
                    Headers(("Echo-Content-Type", "application/merge-patch+json")),
                    Body(new SentRequest("PATCH", "/requests", ConfirmedCartJson)))
            ], TestContext.Current.CancellationToken);

    public static TheoryData<TestStep> RequestsWithEveryOption => new()
    {
        Get("/requests", new() { Query = new { page = 2 }, Headers = [("X-Tenant", "acme")], Configure = (request, _) => request.Headers.Add("X-Trace", "on") }),
        Post("/requests", ConfirmedCart, new() { Query = new { page = 2 }, Headers = [("X-Tenant", "acme")], Configure = (request, _) => request.Headers.Add("X-Trace", "on") })
    };

    [Theory]
    [MemberData(nameof(RequestsWithEveryOption))]
    public Task PassingEveryOption_SendsAllOfThem(TestStep request) =>
        api.Given()
            .When(request)
            .Then([ExpectResponse(OK, Headers(("X-Query", "?page=2"), ("Echo-X-Tenant", "acme"), ("Echo-X-Trace", "on")))],
                TestContext.Current.CancellationToken);

    [Fact]
    public Task ConfiguringTheRequestFromTheEarlierSteps_SendsTheConfiguredRequest() =>
        api.Given(Post("/carts"))
            .When(Get("/requests", new() { Configure = (request, ctx) => request.RequestUri = new Uri($"/requests/{ctx.CreatedId()}", UriKind.Relative) }))
            .Then([ExpectResponse(OK, Body(ctx => new SentRequest("GET", $"/requests/{ctx.CreatedId()}", "")))],
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task SendingABodyHeaderWithoutABody_FailsNamingTheHeader()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            api.Given()
                .When(Get("/requests", new() { Headers = [("Content-Type", "application/json")] }))
                .Then([ExpectResponse(OK)], TestContext.Current.CancellationToken));

        Assert.Contains("Header Content-Type describes a request body, but the GET request to /requests has no body.", error.ToString());
    }
}
