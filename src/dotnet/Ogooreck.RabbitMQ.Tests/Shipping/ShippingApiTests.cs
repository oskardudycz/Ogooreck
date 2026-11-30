using Ogooreck.RabbitMQ.Tests.Fixtures;
using Ogooreck.Sample.RabbitMQ.Events;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.RabbitMQ.Tests.Fixtures.ShopRequests;

namespace Ogooreck.RabbitMQ.Tests.Shipping;

public class ShippingApiTests(ShopApi shop): IClassFixture<ShopApi>
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    #region RabbitMQCatchUp

    [Fact]
    public Task CheckingOut_ShipsTheOrder() =>
        shop.Given()
            .When(CheckOut(cartId))
            .Then([
                ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId),
                    new ShipOrder(cartId)),
                ExpectCausation(Published(new OrderPlaced(cartId),
                    Sent(new ShipOrder(cartId))))
            ], ct);

    [Fact]
    public Task ViewingACheckedOutOrder_ShowsItShipped() =>
        shop.Given(CheckOut(cartId))
            .When(GetOrder(cartId))
            .Then([ExpectResponse(OK, Body(new { status = "Shipped" }))], ct);

    #endregion

    #region RabbitMQPublishSetup

    [Fact]
    public Task ViewingAnOrderAfterItWasPublished_ShowsItShipped() =>
        shop.Given(Publish(new OrderPlaced(cartId)))
            .When(GetOrder(cartId))
            .Then([
                ExpectResponse(OK, Body(new { status = "Shipped" }))
            ], ct);

    [Fact]
    public Task PublishingAnOrderPlaced_SendsShipOrder() =>
        shop.Given()
            .When(Publish(new OrderPlaced(cartId)))
            .Then([
                ExpectCausation(Published(new OrderPlaced(cartId),
                    Sent(new ShipOrder(cartId))))
            ], ct);

    #endregion

    [Fact]
    public Task PublishingMessagesInGiven_LeavesThemOutOfTheWhenStepsMessages() =>
        shop.Given(Publish(new OrderPlaced(cartId)))
            .When(GetOrder(cartId))
            .Then([ExpectNothingPublished()], ct);
}
