using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Responses;

public class AppJsonOptionsTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    [Fact]
    public async Task ExpectingABodyWithAnEnumTheAppSendsAsAString_UsesTheAppsJsonOptions()
    {
        var cartId = Guid.NewGuid();

        await api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(GetOrder(cartId))
            .Then([ExpectResponse(OK,
                Body(new { status = OrderStatus.Placed }),
                Satisfying(async response =>
                    Assert.Contains("\"status\":\"Placed\"", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))))], TestContext.Current.CancellationToken);
    }

    #region ApiTypedBody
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
    #endregion

    [Fact]
    public async Task RejectingATypedBody_FailsTheScenarioWithTheAssertion()
    {
        var cartId = Guid.NewGuid();

        var error = await Assert.ThrowsAsync<Xunit.Sdk.EqualException>(() =>
            api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
                .When(GetOrder(cartId))
                .Then([ExpectResponse(OK, Body<Order>(order =>
                    Assert.Equal("another order", order.Id)))], TestContext.Current.CancellationToken));

        Assert.Contains("another order", error.Message);
        Assert.Contains(cartId.ToString(), error.Message);
    }
}
