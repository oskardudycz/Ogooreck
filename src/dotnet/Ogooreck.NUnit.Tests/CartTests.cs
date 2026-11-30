using System.Net.Http.Json;
using NUnit.Framework;
using Ogooreck.API;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.NUnit.Tests;

public class CartTests
{

    [Test]
    public async Task ViewingACart_ShowsItsProducts()
    {
        var ct = TestContext.CurrentContext.CancellationToken;
        await using var api = For<Program>();

        var cartId = Guid.NewGuid();

        await api.Given(Request(client => client.PostAsJsonAsync(
                    $"/carts/{cartId}/products", new { product = "socks" }, ct)))
            .When(Request(client => client.GetAsync($"/carts/{cartId}", ct)))
            .Then([ExpectResponse(OK,
                Body(new { products = new[] { "socks" } }))], ct);
    }

    [Test]
    public async Task ExpectingTheWrongStatus_FailsWithOgooreckMessageAsAPlainException()
    {
        var ct = TestContext.CurrentContext.CancellationToken;
        await using var api = For<Program>();

        await Assert.ThatAsync(() => api.Given()
                .When(Request(client => client.GetAsync($"/carts/{Guid.NewGuid()}", ct)))
                .Then([ExpectResponse(OK)], ct),
            Throws.TypeOf<Ogooreck.Assertions.AssertionException>()
                .And.Message.Contains("200")
                .And.Message.Contains("404"));
    }
}
