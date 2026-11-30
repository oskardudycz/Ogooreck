using Ogooreck.API;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Kafka.Tests.Fixtures;

public static class ShopRequests
{
    public static TestStep GetCart(Guid cartId) =>
        Request(client => client.GetAsync($"/carts/{cartId}", TestContext.Current.CancellationToken));

    public static TestStep CheckOut(Guid cartId) =>
        Request(client => client.PostAsync($"/carts/{cartId}/checkout", null, TestContext.Current.CancellationToken));

    public static TestStep CheckOutAndShip(Guid cartId) =>
        Request(client => client.PostAsync($"/carts/{cartId}/checkout-and-ship", null, TestContext.Current.CancellationToken));

    public static TestStep CheckOutOrderingLater(Guid cartId) =>
        Request(client => client.PostAsync($"/carts/{cartId}/checkout-ordering-later", null, TestContext.Current.CancellationToken));

    public static TestStep CheckOutShippingLater(Guid cartId) =>
        Request(client => client.PostAsync($"/carts/{cartId}/checkout-shipping-later", null, TestContext.Current.CancellationToken));

    public static TestStep CheckStock(string product) =>
        Request(client => client.PostAsync($"/stock/{product}/checks", null, TestContext.Current.CancellationToken));
}
