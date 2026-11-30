using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.Assertions;
using Ogooreck.RabbitMQ.Tests.Fixtures;
using Ogooreck.Sample.RabbitMQ.Events;
using Ogooreck.Sample.RabbitMQ.Orders;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.RabbitMQ.Tests.Fixtures.ShopRequests;

namespace Ogooreck.RabbitMQ.Tests;

public class OwnAppTests(RabbitMQBroker broker)
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task StoppingAndDisposingTheAppTogether_Completes()
    {
        await using var app = new RabbitMQApi(broker, AppSettings.Own());
        await app.Given().When(CheckOut(cartId)).Then([ExpectResponse(Accepted)], ct);
        var host = app.Services.Provider.GetRequiredService<IHost>();

        await Task.WhenAll(host.StopAsync(ct), app.DisposeAsync().AsTask());
    }

    [Fact]
    public async Task CheckingOutTwentyCartsWithFourHandlersAtOnce_ShipsAllBeforeTheCatchUpEnds()
    {
        var cartIds = Enumerable.Range(0, 20).Select(_ => Guid.NewGuid()).ToList();
        await using var app = new RabbitMQApi(broker, AppSettings.Own() with { DispatchConcurrency = 4 });
        foreach (var id in cartIds)
            app.Faults.HoldShippingOf(id);
        await using var shop = app.With(spec => spec.CatchUp(async (step, token) =>
        {
            await step(token);
            foreach (var id in cartIds)
                app.Faults.ReleaseShippingOf(id);
        }));

        await shop.Given()
            .When(CheckOutEach(cartIds))
            .Then([ExpectResponse(Accepted)], ct);

        Assert.Equal(20, app.Services.Provider.GetRequiredService<OrderStatuses>().ShippedCount);
    }

    [Fact]
    public async Task CatchingUp_KeepsItsProbeAwayFromTheAppsHandler()
    {
        var cartIds = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToList();
        await using var shop = new RabbitMQApi(broker, AppSettings.Own());

        await shop.Given()
            .When(CheckOutEach(cartIds))
            .Then([ExpectResponse(Accepted)], ct);

        Assert.Equal(3, shop.Services.Provider.GetRequiredService<OrderStatuses>().Handled);
    }

    [Fact]
    public async Task BlockedHandler_FailsTheCatchUpAtTheDeadlineNamingTheQueue()
    {
        var clock = new FakeTimeProvider();
        var deadline = TimeSpan.FromSeconds(2);
        await using var app = new RabbitMQApi(broker, AppSettings.Own() with { Deadline = deadline });
        app.Faults.BlockTheHandlerOf(cartId);
        await using var shop = app.With(spec => spec.Clock(clock)
            .CatchUp(async (step, token) =>
            {
                await step(token);
                await app.Faults.HandlerBlocked.WaitAsync(token);
            })
            .CatchUp(_ =>
            {
                clock.Advance(deadline);
                return Task.CompletedTask;
            }));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given().When(CheckOut(cartId)).Then([], ct));

        Assert.Contains($"RabbitMQ queue {app.Queues.ShippingQueue}: not caught up. Handlers running: 1. Requeues pending: 0.",
            error.Message);
    }

    [Fact]
    public async Task AppThatOnlyPublishes_RecordsTheMessageAndCatchesUpAtOnce()
    {
        await using var shop = new RabbitMQApi(broker,
            AppSettings.Own() with { ShipOrders = false, Deadline = TimeSpan.FromSeconds(2) });

        await shop.Given(Attempt(GetOrder(cartId)))
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId))], ct);
    }

    [Fact]
    public async Task CheckingOutWithAnAutoAckConsumer_ShipsTheOrderBeforeTheExactCheck()
    {
        await using var shop = new RabbitMQApi(broker, AppSettings.Own() with { AutoAck = true });

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }
}
