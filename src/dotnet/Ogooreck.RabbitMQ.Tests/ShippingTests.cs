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
    public async Task CheckingOut_PublishesTheShipmentBeforeTheExactCheck()
    {
        await broker.App.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task ViewingACheckedOutOrder_ShowsItShippedWithoutEventually()
    {
        await broker.App.Given(CheckOut(cartId))
            .When(GetOrder(cartId))
            .Then([ExpectResponse(OK, Body(new { status = "Shipped" }))], ct);
    }

    [Fact]
    public async Task PublishingWithTheRecommendedHeaders_NeedsNoReadFunction()
    {
        await broker.App.Given()
            .When(CheckOut(cartId))
            .Then([
                ExpectCausation(Published(new OrderPlaced(cartId),
                    Sent(new ShipOrder(cartId))))
            ], ct);
    }

    [Fact]
    public async Task CheckingOutWhileShippingNacksOnce_ShipsTheOrderOnRedelivery()
    {
        broker.App.Faults.NackTheFirstTryOf(cartId);

        await broker.App.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task CheckingOutWhileShippingRejectsOnce_ShipsTheOrderOnRedelivery()
    {
        broker.App.Faults.RejectTheFirstTryOf(cartId);

        await broker.App.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task CheckingOutWhileShippingIsSlow_ShipsTheOrderBeforeTheExactCheck()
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
    public async Task CheckingOutToAMissingExchange_FailsTheRequestAndRecordsNothing()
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
