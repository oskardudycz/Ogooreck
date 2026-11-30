using System.Net.Http.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Ogooreck.API;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.MSTest.Tests;

[TestClass]
public class CartTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task ViewingACart_ShowsItsProducts()
    {
        var ct = TestContext.CancellationToken;
        await using var api = For<Program>();

        var cartId = Guid.NewGuid();

        await api.Given(Request(client => client.PostAsJsonAsync(
                    $"/carts/{cartId}/products", new { product = "socks" }, ct)))
            .When(Request(client => client.GetAsync($"/carts/{cartId}", ct)))
            .Then([ExpectResponse(OK,
                Body(new { products = new[] { "socks" } }))], ct);
    }

    [TestMethod]
    public async Task ExpectingTheWrongStatus_FailsWithOgooreckMessageAsAPlainException()
    {
        var ct = TestContext.CancellationToken;
        await using var api = For<Program>();

        var error = await Assert.ThrowsExactlyAsync<Ogooreck.Assertions.AssertionException>(() =>
            api.Given()
                .When(Request(client => client.GetAsync($"/carts/{Guid.NewGuid()}", ct)))
                .Then([ExpectResponse(OK)], ct));

        Assert.Contains("200", error.Message);
        Assert.Contains("404", error.Message);
    }
}
