using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Ogooreck.Assertions;
using RabbitMQ.Client;

namespace Ogooreck.RabbitMQ;

internal sealed class RabbitMQCatchUp(SpecificationPluginRegistration registration, object origin, string[] waitingOnlyFor,
    Func<RabbitMQMessage, Observed> read): ICatchUp
{
    public async Task CatchUp(CatchUpContext context)
    {
        var host = registration.AppServices.GetRequiredKeyedService<HostState>(origin);
        if (host.Connection is not { } connection)
            return;

        var waited = host.ConsumedQueues.Where(queue => waitingOnlyFor.Length == 0 || waitingOnlyFor.Contains(queue)).ToArray();
        foreach (var queue in waited)
            NotCaughtUp(context, host, queue);
        var failures = new List<string>();
        foreach (var queue in waited)
        {
            var consumers = await ConsumersOf(connection, queue, context.Token);
            var decorated = host.DecoratedConsumersOn(queue);
            if (consumers > decorated)
                failures.Add(
                    $"Queue {queue} has {consumers} consumers, but Ogooreck decorates {decorated}, so another consumer can take the probe. Resolve the consumer from the app's service provider, so that the plugin wraps it, or configure the RabbitMQ plugin with .CatchingUpWith(...) and your own wait.");
        }

        if (failures.Count > 0)
            throw new AssertionException(string.Join(Environment.NewLine, failures));

        var probes = await PublishProbes(connection, waited, context.Token);
        while (true)
        {
            var changed = host.Changed;
            foreach (var report in host.TakeReports().Where(report => waited.Contains(report.Delivery.Queue)))
                if (report.Failed)
                    context.Failed(ConsumerOf(report.Delivery.Queue), read(report.Delivery.Message), report.Error!);
                else
                    context.Skipped(ConsumerOf(report.Delivery.Queue), read(report.Delivery.Message), report.Error);

            var behind = 0;
            foreach (var (probe, queue) in probes)
                if (host.ProbeCounts(probe, queue))
                    context.CaughtUp(ConsumerOf(queue));
                else
                {
                    behind++;
                    NotCaughtUp(context, host, queue);
                }

            if (behind == 0)
                return;
            await changed.WaitAsync(context.Token);
        }
    }

    public static string ConsumerOf(string queue) => $"RabbitMQ queue {queue}";

    private static void NotCaughtUp(CatchUpContext context, HostState host, string queue) =>
        context.NotCaughtUp(ConsumerOf(queue),
            $"not caught up. Handlers running: {host.RunningOn(queue)}. Requeues pending: {host.PendingRequeuesOn(queue)}");

    private static async Task<int> ConsumersOf(IConnection connection, string queue, CancellationToken ct)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        return (int)(await channel.QueueDeclarePassiveAsync(queue, ct)).ConsumerCount;
    }

    private static async Task<Dictionary<string, string>> PublishProbes(IConnection connection,
        IEnumerable<string> queues, CancellationToken ct)
    {
        var probes = new Dictionary<string, string>();
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        foreach (var queue in queues)
        {
            var probe = Guid.NewGuid().ToString();
            var properties = new BasicProperties
            {
                Headers = new Dictionary<string, object?> { [ConsumerProxy.ProbeHeader] = probe }
            };
            await channel.BasicPublishAsync(string.Empty, queue, false, properties, ReadOnlyMemory<byte>.Empty, ct);
            probes[probe] = queue;
        }

        return probes;
    }
}
