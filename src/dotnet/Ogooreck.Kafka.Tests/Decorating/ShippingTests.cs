using Ogooreck.Kafka.Tests.Fixtures;
using Ogooreck.Sample.Kafka.Events;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Kafka.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Kafka.Tests.Decorating;

public class ShippingTests(KafkaBroker broker)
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
    public async Task ViewingACheckedOutCart_ShowsItShippedWithoutEventually()
    {
        await broker.App.Given(CheckOut(cartId))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK, Body(new { cartId, shipped = true }))], ct);
    }

    [Fact]
    public async Task CheckingOutWhileShippingFailsOnce_ShipsTheOrderOnRetry()
    {
        broker.Faults.FailFirstTryOf(cartId);

        await broker.App.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task ViewingACartWhoseShippingFailedOnce_ShowsItShipped()
    {
        broker.Faults.FailFirstTryOf(cartId);

        await broker.App.Given(CheckOut(cartId))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK, Body(new { cartId, shipped = true }))], ct);
    }

    [Fact]
    public async Task CheckingOutTwoCartsWhileShippingIsSlow_ShipsBoth()
    {
        var otherCartId = Guid.NewGuid();
        broker.Faults.HoldShippingOf(cartId);
        broker.Faults.HoldShippingOf(otherCartId);
        await using var shop = broker.App.With(spec => spec.CatchUp(async (step, token) =>
        {
            await step(token);
            broker.Faults.ReleaseShippingOf(cartId);
            broker.Faults.ReleaseShippingOf(otherCartId);
        }));

        await shop.Given()
            .When(Request(async client =>
            {
                await client.PostAsync($"/carts/{cartId}/checkout", null, ct);
                return await client.PostAsync($"/carts/{otherCartId}/checkout", null, ct);
            }))
            .Then([
                ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId),
                    new CartConfirmed(otherCartId), new OrderPlaced(otherCartId),
                    new ShipOrder(cartId), new ShipOrder(otherCartId))
            ], ct);
    }
}
