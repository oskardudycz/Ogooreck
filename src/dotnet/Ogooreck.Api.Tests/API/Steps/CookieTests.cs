using Microsoft.Extensions.Time.Testing;
using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Steps;

public class CookieTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public Task RequestingWithoutSendingCookies_SendsNone() =>
        api.Given(Post("/carts"))
            .When(Get("/cart"))
            .Then([ExpectResponse(NotFound)], ct);

    [Fact]
    public Task SendingCookiesAfterTheCookieWasDeleted_SendsNone() =>
        api.Given(
                Post("/carts"),
                Post(ctx => $"/carts/{ctx.CreatedId()}/products", new { product = "socks" }),
                Post(ctx => $"/carts/{ctx.CreatedId()}/checkout"))
            .When(Get("/headers", new() { SendCookies = true }))
            .Then([ExpectResponse(OK, Body<Dictionary<string, string>>(headers => Assert.DoesNotContain("Cookie", headers.Keys)))], ct);

    [Fact]
    public async Task SendingCookiesAfterTheCookieExpired_SendsNone()
    {
        var clock = new FakeTimeProvider();
        await using var spec = api.With(setup => setup.Clock(clock));

        await spec.Given(
                Post("/carts"),
                Action(_ =>
                {
                    clock.Advance(TimeSpan.FromDays(31));
                    return Task.CompletedTask;
                }))
            .When(Get("/cart", new() { SendCookies = true }))
            .Then([ExpectResponse(NotFound)], ct);
    }

    [Fact]
    public Task SendingCookiesAfterTwoResponsesSetTheSameCookie_SendsTheLastOne() =>
        api.Given(Post("/carts"), Post("/carts"))
            .When(Get("/cart", new() { SendCookies = true }))
            .Then([
                ExpectResponse(OK, ctx => [
                    Body(new { id = ctx.ResponsesOf(HttpMethod.Post, "/carts").Last().Headers.Location!.OriginalString["/carts/".Length..] })
                ])
            ], ct);

    [Fact]
    public Task SendingCookiesToAPageInsideTheCookiePath_SendsTheCookie() =>
        api.Given(Post("/cookies", new[] { "cart=1; path=/headers" }))
            .When(Get("/headers", new() { SendCookies = true }))
            .Then([ExpectResponse(OK, Body<Dictionary<string, string>>(headers => Assert.Equal("cart=1", headers["Cookie"])))], ct);

    [Fact]
    public Task SendingCookiesToAPageOutsideTheCookiePath_SendsNone() =>
        api.Given(Post("/cookies", new[] { "cart=1; path=/carts" }))
            .When(Get("/headers", new() { SendCookies = true }))
            .Then([ExpectResponse(OK, Body<Dictionary<string, string>>(headers => Assert.DoesNotContain("Cookie", headers.Keys)))], ct);

    [Fact]
    public Task SendingCookiesAfterTheAppSetACookieForAnotherSite_SendsOnlyItsOwn() =>
        api.Given(Post("/cookies", new[] { "cart=1; path=/", "partner-cart=1; domain=partner.example; path=/" }))
            .When(Get("/headers", new() { SendCookies = true }))
            .Then([ExpectResponse(OK, Body<Dictionary<string, string>>(headers => Assert.Equal("cart=1", headers["Cookie"])))], ct);

    [Fact]
    public Task ReadingCookies_GivesTheValuesTheEarlierResponsesSet() =>
        api.Given(Post("/carts"))
            .When(Get(ctx => $"/carts/{ctx.Cookies["cart"]!.Value}"))
            .Then([ExpectResponse(OK, Body(ctx => new { id = ctx.CreatedId() }))], ct);
}
