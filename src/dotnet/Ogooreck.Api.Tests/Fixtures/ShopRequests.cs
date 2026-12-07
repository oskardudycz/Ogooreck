using System.Net.Http.Headers;
using Ogooreck.API;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.Fixtures;

public static class ShopRequests
{
    #region ApiRequests

    public static TestStep CreateCart() =>
        Post("/carts");

    public static TestStep AddProduct(Guid cartId, string product) =>
        Post($"/carts/{cartId}/products", new { product });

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

    #endregion

    public static TestStep GetCartSummary(Guid cartId) =>
        Request(client => client.GetAsync($"/carts/{cartId}/summary", TestContext.Current.CancellationToken));

    public static TestStep CheckOut(Guid cartId, string correlationId) =>
        Request(client =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"/carts/{cartId}/checkout");
            request.Headers.Add("X-Correlation-Id", correlationId);
            return client.SendAsync(request, TestContext.Current.CancellationToken);
        });

    public static TestStep ExpireCart(Guid cartId) =>
        Request(client => client.PostAsync($"/carts/{cartId}/expiry", null, TestContext.Current.CancellationToken));

    public static TestStep GetOrderExport(Guid orderId) =>
        Request(client => client.GetAsync($"/orders/{orderId}/export", TestContext.Current.CancellationToken));

    public static TestStep GetCartOrder(Guid cartId) =>
        Request(client => client.GetAsync($"/carts/{cartId}/order", TestContext.Current.CancellationToken));

    public static TestStep GetOrder(Guid orderId) =>
        Request(client => client.GetAsync($"/orders/{orderId}", TestContext.Current.CancellationToken));

    public static TestStep GetOrderPage(Guid orderId) =>
        Request(client => client.GetAsync($"/orders/{orderId}/page", TestContext.Current.CancellationToken));

    public static TestStep RememberCart(Guid cartId) =>
        Request(client => client.PostAsync($"/carts/{cartId}/remember", null, TestContext.Current.CancellationToken));

    public static TestStep RememberCartForTheVisit(Guid cartId) =>
        Post($"/carts/{cartId}/remember-for-visit");

    public static TestStep RememberCartOnCartPages(Guid cartId) =>
        Post($"/carts/{cartId}/remember-on-cart-pages");

    public static TestStep RememberCartWithThePartnerSite(Guid cartId) =>
        Post($"/carts/{cartId}/remember-with-partner");

    public static TestStep ForgetTheRememberedCart() =>
        Delete("/carts/remembered");

    public static TestStep GetTraceparent() =>
        Request(client => client.GetAsync("/traceparent", TestContext.Current.CancellationToken));
}
