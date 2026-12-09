using System.Net.Http.Json;
using Ogooreck.API;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Marten.Tests.Fixtures;

public static class ShopRequests
{
    public static TestStep AddProduct(Guid cartId, string product) =>
        Request(client => client.PostAsJsonAsync($"/carts/{cartId}/products", new { product },
            TestContext.Current.CancellationToken));

    public static TestStep GetCart(Guid cartId) =>
        Request(client => client.GetAsync($"/carts/{cartId}", TestContext.Current.CancellationToken));

    public static TestStep CheckOut(Guid cartId) =>
        Request(client => client.PostAsync($"/carts/{cartId}/checkout", null, TestContext.Current.CancellationToken));

    public static TestStep ExpireOrder(Guid cartId) =>
        Request(client => client.PostAsync($"/orders/{cartId}/expire", null, TestContext.Current.CancellationToken));

    public static TestStep CheckOutAndShip(Guid cartId) =>
        Request(client => client.PostAsync($"/carts/{cartId}/checkout-and-ship", null, TestContext.Current.CancellationToken));
}
