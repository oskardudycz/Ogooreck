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
}
