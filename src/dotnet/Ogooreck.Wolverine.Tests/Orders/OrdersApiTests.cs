using Ogooreck.Sample.Wolverine.Events;
using Ogooreck.Sample.Wolverine.Orders.Paying;
using Ogooreck.Wolverine.Tests.Fixtures;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Wolverine.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Wolverine.Tests.Orders;

public class OrdersApiTests(ShopApi api): IClassFixture<ShopApi>
{
    private static readonly DateTimeOffset now = ShopApi.Now;

    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    #region WolverineExpectPublished

    [Fact]
    public Task CheckingOut_ConfirmsTheCartAndPlacesTheOrder() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([
                ExpectResponse(Accepted),
                ExpectPublished(
                    new CartConfirmed(cartId, now),
                    new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] })
            ], ct);

    [Fact]
    public Task ViewingACart_PublishesNothing() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK), ExpectNothingPublished()], ct);

    #endregion

    #region WolverinePublishSetup

    [Fact]
    public Task PublishingAddedProductsInGiven_ShowsThemInTheCart() =>
        api.Given(Publish(
                new ProductAdded(cartId, "socks", 7.5m, now),
                new ProductAdded(cartId, "shoes", 49.9m, now)))
            .When(GetCart(cartId))
            .Then([
                ExpectResponse(OK,
                    Body(new { products = new[] { "socks", "shoes" } }))
            ], ct);

    #endregion

    [Fact]
    public Task PublishingMessagesInGiven_LeavesThemOutOfTheWhenStepsMessages() =>
        api.Given(Publish(new ProductAdded(cartId, "socks", 7.5m, now)))
            .When(GetCart(cartId))
            .Then([ExpectNothingPublished()], ct);

    #region WolverinePublish

    [Fact]
    public Task ConfirmingThePaymentOfAnOrder_MarksItPaid() =>
        api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(Publish(new PaymentConfirmed(cartId)))
            .Then([ExpectPublished(new OrderPaid(cartId))], ct);

    #endregion

    #region WolverineAction

    [Fact]
    public async Task LeavingACartForADay_ExpiresIt()
    {
        await using var shop = new ShopApi();

        await shop.Given(AddProduct(cartId, "socks"))
            .When(Action(_ =>
            {
                shop.AppClock.Advance(TimeSpan.FromDays(1));
                return Task.CompletedTask;
            }))
            .Then([ExpectPublished(new CartExpired(cartId))], ct);
    }

    #endregion

    #region WolverineEventually

    [Fact]
    public Task ReadingACheckedOutOrder_EventuallyShowsItPlaced() =>
        api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(Eventually(GetOrder(cartId)))
            .Then([ExpectResponse(OK, Body(new { status = "Placed" }))], ct);

    #endregion
}
