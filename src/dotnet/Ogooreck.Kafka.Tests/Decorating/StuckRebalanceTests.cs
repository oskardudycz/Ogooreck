using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.Assertions;
using Ogooreck.Kafka.Tests.Fixtures;
using Ogooreck.Sample.Kafka.Shipping;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Kafka.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Kafka.Tests.Decorating;

public class StuckRebalanceTests(KafkaBroker broker): IAsyncDisposable
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;
    private readonly List<KafkaApi> apps = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var app in apps)
            await app.DisposeAsync();
    }

    [Fact]
    public async Task AMemberThatDoesNotPoll_LeavesAnotherMemberOfTheGroupWithoutAnAssignment_FailingItsFirstStep()
    {
        var stopped = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Ogooreck" or "Ogooreck.Kafka",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        var group = await GroupWithAMemberThatDoesNotPoll();

        var error = await FirstStepOf(group);

        Assert.Contains($"Kafka consumer group {group.ShippingGroupId}: has no partitions assigned.", error.Message);
        var joiningStart = stopped
            .Where(span => span.DisplayName == "start plugin KafkaPlugin`2" &&
                           $"{span.GetTagItem("test.case.name")}".StartsWith($"{typeof(StuckRebalanceTests).FullName}.", StringComparison.Ordinal))
            .MaxBy(span => span.StartTimeUtc)!;
        var waiting = stopped.Single(span =>
            span.ParentSpanId == joiningStart.SpanId && span.DisplayName == "Kafka wait for the consumers' assignment and fetching");
        Assert.Contains("has no partitions assigned", waiting.Events.First().Name);
    }

    private async Task<AppSettings> GroupWithAMemberThatDoesNotPoll()
    {
        var group = AppSettings.Own(await broker.NewTopic());
        var services = new AppServicesPlugin();
        var blocked = Track(new KafkaApi(broker, group with { BlockHandler = true },
            Messaging.Kafka.CatchingUpWith(_ => Task.CompletedTask), services));
        await blocked.Given().When(PlaceOrderToShip(cartId)).Then([ExpectResponse(NoContent)], ct);
        var faults = services.Services.GetRequiredService<ShippingFaults>();
        await faults.HandlerBlocked.WaitAsync(ct);
        return group;
    }

    private async Task<AssertionException> FirstStepOf(AppSettings group)
    {
        var joining = Track(new KafkaApi(broker, group with { Deadline = TimeSpan.FromSeconds(2), BlockHandler = false },
            Messaging.Kafka));
        return await Assert.ThrowsAsync<AssertionException>(() =>
            joining.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct));
    }

    private KafkaApi Track(KafkaApi app)
    {
        apps.Add(app);
        return app;
    }
}
