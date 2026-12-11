using Ogooreck.API;
using Ogooreck.RabbitMQ.Tests.Fixtures;
using RabbitMQ.Client;
using Xunit;

namespace Ogooreck.RabbitMQ.Tests.Tracking;

public class ProbeTrackingTests(RabbitMQBroker broker)
{
    private const string Queue = "shipping";
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ProbeArrivingBeforeTheProbeAheadOfIt_CountsOnceThatOneArrives()
    {
        await using var connection = await new ConnectionFactory { Uri = new Uri(broker.ConnectionString) }.CreateConnectionAsync(ct);
        await using var inner = await connection.CreateChannelAsync(cancellationToken: ct);
        var channel = new ChannelState(inner);
        var host = new HostState(new Recorded<RabbitMQMessage>(), new CallOrder(), attempts: 3, new MessageHeaders());
        host.ProbeArrived("second", new ProbeArrival(channel, 2));
        var changed = host.Changed;

        host.ProbeArrived("first", new ProbeArrival(channel, 1));

        Assert.True(changed.IsCompleted);
        Assert.True(host.ProbeCounts("second", Queue));
    }

    [Fact]
    public async Task ProbeArrivingBeforeAMessagePastItsAttemptsIsDone_CountsOnceThatOneIsDone()
    {
        await using var connection = await new ConnectionFactory { Uri = new Uri(broker.ConnectionString) }.CreateConnectionAsync(ct);
        await using var inner = await connection.CreateChannelAsync(cancellationToken: ct);
        var channel = new ChannelState(inner);
        var host = new HostState(new Recorded<RabbitMQMessage>(), new CallOrder(), attempts: 1, new MessageHeaders());
        var body = "{}"u8.ToArray();
        var delivery = new Delivery(Queue, MessageKey.Of(Queue, body), new RabbitMQMessage("", Queue, new BasicProperties(), body));
        host.HandlerStarted(delivery, redelivered: false);
        host.HandlerDone(channel, 1, delivery, counted: true);
        var counted = host.HandlerStarted(delivery, redelivered: true);
        host.ProbeArrived("probe", new ProbeArrival(channel, 3));
        var changed = host.Changed;

        host.HandlerDone(channel, 2, delivery, counted);

        Assert.True(changed.IsCompleted);
        Assert.True(host.ProbeCounts("probe", Queue));
    }
}
