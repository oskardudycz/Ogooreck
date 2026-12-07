using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Ogooreck.API;
using RabbitMQ.Client;

namespace Ogooreck.RabbitMQ;

internal sealed class HostState(Recorded<RabbitMQMessage> published, int attempts, MessageHeaders headers)
{
    private readonly Lock gate = new();
    private readonly CallOrder order = new(arguments => HeaderOf((IReadOnlyBasicProperties)arguments[3]!, headers.Traceparent));
    private readonly ConcurrentDictionary<string, ProbeArrival> probes = new();
    private readonly Dictionary<string, int> decoratedConsumers = [];
    private readonly Dictionary<string, int> running = [];
    private readonly List<(string Queue, MessageKey Message)> pendingRequeues = [];
    private readonly Dictionary<(string Queue, MessageKey Message), int> deliveries = [];
    private readonly Dictionary<(string Queue, MessageKey Message), Exception> lastErrors = [];
    private readonly HashSet<(string Queue, MessageKey Message)> failing = [];
    private readonly List<DeliveryReport> reports = [];
    private int reported;
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IConnection? Connection { get; private set; }

    public Task Changed
    {
        get
        {
            lock (gate)
                return changed.Task;
        }
    }

    public IReadOnlyCollection<string> ConsumedQueues
    {
        get
        {
            lock (gate)
                return [.. decoratedConsumers.Keys];
        }
    }

    public IConnection Decorate(IConnection inner)
    {
        lock (gate)
            Connection = inner;
        return ConnectionProxy.Create(inner, this);
    }

    public IChannel Decorate(IChannel inner)
    {
        var recording = CallRecorder.Wrap(inner, nameof(IChannel.BasicPublishAsync), Published, order);
        return ChannelProxy.Create(recording, new ChannelState(inner), this);
    }

    public int DecoratedConsumersOn(string queue)
    {
        lock (gate)
            return decoratedConsumers.GetValueOrDefault(queue);
    }

    public int RunningOn(string queue)
    {
        lock (gate)
            return running.GetValueOrDefault(queue);
    }

    public int PendingRequeuesOn(string queue)
    {
        lock (gate)
            return pendingRequeues.Count(pending => pending.Queue == queue);
    }

    public void Consuming(string queue) =>
        Changing(() => decoratedConsumers[queue] = decoratedConsumers.GetValueOrDefault(queue) + 1);

    public bool HandlerStarted(Delivery delivery, bool redelivered)
    {
        var counted = false;
        Changing(() =>
        {
            var key = (delivery.Queue, delivery.Key);
            var delivered = redelivered ? deliveries.GetValueOrDefault(key) + 1 : 1;
            deliveries[key] = delivered;
            if (redelivered)
                pendingRequeues.Remove(key);
            if (failing.Contains(key))
                return;
            if (delivered > attempts)
            {
                failing.Add(key);
                reports.Add(new DeliveryReport(delivery, true,
                    lastErrors.GetValueOrDefault(key) ?? new InvalidOperationException($"delivered {delivered} times")));
                return;
            }

            running[delivery.Queue] = running.GetValueOrDefault(delivery.Queue) + 1;
            counted = true;
        });
        return counted;
    }

    public void HandlerFailed(Delivery delivery, Exception error)
    {
        lock (gate)
            lastErrors[(delivery.Queue, delivery.Key)] = error;
    }

    public void HandlerDone(ChannelState channel, ulong deliveryTag, Delivery delivery, bool counted) =>
        Changing(() =>
        {
            channel.Done(deliveryTag);
            if (counted)
                running[delivery.Queue]--;
        });

    public void RequeuePending(IEnumerable<Delivery> requeued) =>
        Changing(() => pendingRequeues.AddRange(requeued.Select(delivery => (delivery.Queue, delivery.Key)).Where(key => !failing.Contains(key))));

    public void RequeueFailed(IEnumerable<Delivery> requeued) =>
        Changing(() =>
        {
            foreach (var delivery in requeued)
                pendingRequeues.Remove((delivery.Queue, delivery.Key));
        });

    public void Rejected(IEnumerable<Delivery> rejected) =>
        Changing(() =>
        {
            foreach (var delivery in rejected)
            {
                reports.Add(new DeliveryReport(delivery, false, lastErrors.GetValueOrDefault((delivery.Queue, delivery.Key))));
                Forget(delivery);
            }
        });

    public void Acknowledged(IEnumerable<Delivery> acknowledged)
    {
        lock (gate)
            foreach (var delivery in acknowledged)
                Forget(delivery);
    }

    public IReadOnlyList<DeliveryReport> TakeReports()
    {
        lock (gate)
        {
            var taken = reports[reported..];
            reported = reports.Count;
            return taken;
        }
    }

    public void ProbeArrived(string probe, ProbeArrival arrival) =>
        Changing(() =>
        {
            arrival.Channel.Done(arrival.DeliveryTag);
            probes[probe] = arrival;
        });

    public bool ProbeCounts(string probe, string queue) =>
        probes.TryGetValue(probe, out var arrival)
        && arrival.Channel.EveryTagBelowIsDone(arrival.DeliveryTag)
        && RunningOn(queue) == 0
        && PendingRequeuesOn(queue) == 0;

    public static string? HeaderOf(IReadOnlyBasicProperties properties, string name) =>
        properties.Headers is { } headers && headers.TryGetValue(name, out var value)
            ? value is byte[] bytes ? Encoding.UTF8.GetString(bytes) : Convert.ToString(value, CultureInfo.InvariantCulture)
            : null;

    private void Forget(Delivery delivery)
    {
        var key = (delivery.Queue, delivery.Key);
        deliveries.Remove(key);
        lastErrors.Remove(key);
        failing.Remove(key);
    }

    private void Changing(Action change)
    {
        TaskCompletionSource signalled;
        lock (gate)
        {
            change();
            signalled = changed;
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        signalled.SetResult();
    }

    private void Published(object?[] arguments) =>
        published.Add(new RabbitMQMessage(NameOf(arguments[0]), NameOf(arguments[1]),
            (IReadOnlyBasicProperties)arguments[3]!, ((ReadOnlyMemory<byte>)arguments[4]!).ToArray()));

    private static string NameOf(object? name) => name is CachedString cached ? cached.Value : (string)name!;
}
