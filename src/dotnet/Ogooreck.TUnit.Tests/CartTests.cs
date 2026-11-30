using System.Net.Http.Json;
using Ogooreck.API;
using TUnit.Assertions.Extensions;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.TUnit.Tests;

public class CartTests
{
    [Test]
    public async Task ViewingACart_ShowsItsProducts(CancellationToken ct)
    {
        await using var api = For<Program>();

        var cartId = Guid.NewGuid();

        await api.Given(Request(client => client.PostAsJsonAsync(
                    $"/carts/{cartId}/products", new { product = "socks" }, ct)))
            .When(Request(client => client.GetAsync($"/carts/{cartId}", ct)))
            .Then([ExpectResponse(OK,
                Body(new { products = new[] { "socks" } }))], ct);
    }

    [Test]
    public async Task ExpectingTheWrongStatus_FailsWithOgooreckMessageAsAPlainException(CancellationToken ct)
    {
        await using var api = For<Program>();

        await Assert.That(() => api.Given()
                .When(Request(client => client.GetAsync($"/carts/{Guid.NewGuid()}", ct)))
                .Then([ExpectResponse(OK)], ct))
            .Throws<Ogooreck.Assertions.AssertionException>()
            .WithMessageContaining("200")
            .And.WithMessageContaining("404");
    }
}
