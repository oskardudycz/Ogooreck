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
    public Task PlacingAnOrder_ShipsIt() =>
        shop.Given()
            .When(PlaceOrder(cartId))
            .Then([
                ExpectPublished(new OrderPlaced(cartId), new ShipOrder(cartId)),
                ExpectCausation(Published(new OrderPlaced(cartId),
                    Sent(new ShipOrder(cartId))))
            ], ct);

    [Fact]
    public Task AfterPlacingAnOrder_TheOrderIsShipped() =>
        shop.Given(PlaceOrder(cartId))
            .When(GetOrder(cartId))
            .Then([ExpectResponse(OK, Body(new { status = "Shipped" }))], ct);

    #endregion

    #region RabbitMQPublishSetup

    [Fact]
    public Task PublishedOrder_IsShippedBeforeTheNextStep() =>
        shop.Given(Publish(new OrderPlaced(cartId)))
            .When(GetOrder(cartId))
            .Then([
                ExpectResponse(OK, Body(new { status = "Shipped" }))
            ], ct);

    [Fact]
    public Task PublishingAnOrder_ProducesTheShippingCommand() =>
        shop.Given()
            .When(Publish(new OrderPlaced(cartId)))
            .Then([
                ExpectCausation(Published(new OrderPlaced(cartId),
                    Sent(new ShipOrder(cartId))))
            ], ct);

    #endregion

    [Fact]
    public Task MessagesPublishedInGiven_DoNotCountAsTheWhenStepsMessages() =>
        shop.Given(Publish(new OrderPlaced(cartId)))
            .When(GetOrder(cartId))
            .Then([ExpectNothingPublished()], ct);
}
