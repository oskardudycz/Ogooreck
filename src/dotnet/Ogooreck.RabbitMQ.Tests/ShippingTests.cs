using Ogooreck.RabbitMQ.Tests.Fixtures;
using Ogooreck.Sample.RabbitMQ.Events;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.RabbitMQ.Tests.Fixtures.ShopRequests;

namespace Ogooreck.RabbitMQ.Tests;

public class ShippingTests(RabbitMQBroker broker)
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExactCheckPasses_AfterTheConsumerShipsTheOrder()
    {
        await broker.App.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task TheNextStep_SeesTheOrderShipped_WithoutEventually()
    {
        await broker.App.Given(CheckOut(cartId))
            .When(GetOrder(cartId))
            .Then([ExpectResponse(OK, Body(new { status = "Shipped" }))], ct);
    }

    [Fact]
    public async Task RecommendedHeaders_AreReadWithoutAReadFunction()
    {
        await broker.App.Given()
            .When(CheckOut(cartId))
            .Then([
                ExpectCausation(Published(new OrderPlaced(cartId),
                    Sent(new ShipOrder(cartId))))
            ], ct);
    }

    [Fact]
    public async Task NackWithRequeueOnTheFirstTry_ExactCheckStillPasses()
    {
        broker.App.Faults.NackTheFirstTryOf(cartId);

        await broker.App.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task RejectWithRequeueOnTheFirstTry_ExactCheckStillPasses()
    {
        broker.App.Faults.RejectTheFirstTryOf(cartId);

        await broker.App.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task SlowHandler_ExactCheckStillPasses()
    {
        broker.App.Faults.HoldShippingOf(cartId);
        await using var shop = broker.App.With(spec => spec.CatchUp(async (step, token) =>
        {
            await step(token);
            broker.App.Faults.ReleaseShippingOf(cartId);
        }));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task PublishToAMissingExchange_FailsTheRequestAndRecordsNothing()
    {
        broker.App.Faults.PublishToAMissingExchangeFor(cartId);

        await broker.App.Given()
            .When(CheckOut(cartId))
            .Then([
                ExpectResponse(InternalServerError),
                ExpectNothingPublished()
            ], ct);
    }
}
