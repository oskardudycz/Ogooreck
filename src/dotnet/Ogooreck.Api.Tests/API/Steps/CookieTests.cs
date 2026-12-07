using Microsoft.Extensions.Time.Testing;
using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Steps;

public class CookieTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public Task RequestingWithoutSendingCookies_SendsNone() =>
        api.Given(AddProduct(cartId, "socks"), RememberCart(cartId))
            .When(Get("/carts/remembered"))
            .Then([ExpectResponse(NotFound)], ct);

    [Fact]
    public Task SendingCookiesAfterTheCookieWasDeleted_SendsNone() =>
        api.Given(AddProduct(cartId, "socks"), RememberCart(cartId), ForgetTheRememberedCart())
            .When(Get("/headers", new() { SendCookies = true }))
            .Then([ExpectResponse(OK, Body<Dictionary<string, string>>(headers => Assert.DoesNotContain("Cookie", headers.Keys)))], ct);

    [Fact]
    public async Task SendingCookiesAfterTheCookieExpired_SendsNone()
    {
        var clock = new FakeTimeProvider();
        await using var spec = api.With(setup => setup.Clock(clock));

        await spec.Given(
                AddProduct(cartId, "socks"),
                RememberCart(cartId),
                Action(_ =>
                {
                    clock.Advance(TimeSpan.FromDays(31));
                    return Task.CompletedTask;
                }))
            .When(Get("/carts/remembered", new() { SendCookies = true }))
            .Then([ExpectResponse(NotFound)], ct);
    }

    [Fact]
    public async Task SendingCookiesAfterTwoResponsesSetTheSameCookie_SendsTheLastOne()
    {
        var visitedCartId = Guid.NewGuid();

        await api.Given(AddProduct(cartId, "socks"), AddProduct(visitedCartId, "shoes"), RememberCart(cartId), RememberCartForTheVisit(visitedCartId))
            .When(Get("/carts/remembered", new() { SendCookies = true }))
            .Then([ExpectResponse(Found, RedirectsTo($"/carts/{visitedCartId}"))], ct);
    }

    [Fact]
    public Task SendingCookiesToAPageInsideTheCookiePath_SendsTheCookie() =>
        api.Given(AddProduct(cartId, "socks"), RememberCartOnCartPages(cartId))
            .When(Get("/carts/remembered", new() { SendCookies = true }))
            .Then([ExpectResponse(Found, RedirectsTo($"/carts/{cartId}"))], ct);

    [Fact]
    public Task SendingCookiesToAPageOutsideTheCookiePath_SendsNone() =>
        api.Given(AddProduct(cartId, "socks"), RememberCartOnCartPages(cartId))
            .When(Get("/headers", new() { SendCookies = true }))
            .Then([ExpectResponse(OK, Body<Dictionary<string, string>>(headers => Assert.DoesNotContain("Cookie", headers.Keys)))], ct);

    [Fact]
    public Task SendingCookiesAfterTheAppSetACookieForAnotherSite_SendsOnlyItsOwn() =>
        api.Given(AddProduct(cartId, "socks"), RememberCartWithThePartnerSite(cartId))
            .When(Get("/headers", new() { SendCookies = true }))
            .Then([ExpectResponse(OK, Body<Dictionary<string, string>>(headers => Assert.Equal($"cart={cartId}", headers["Cookie"])))], ct);

    [Fact]
    public Task ReadingCookies_GivesTheValuesTheEarlierResponsesSet() =>
        api.Given(AddProduct(cartId, "socks"), RememberCart(cartId))
            .When(Get(ctx => $"/carts/{ctx.Cookies["cart"]!.Value}"))
            .Then([ExpectResponse(OK, Body(new { products = new[] { "socks" } }))], ct);
}
