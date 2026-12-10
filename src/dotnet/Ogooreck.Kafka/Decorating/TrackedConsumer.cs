using System.Collections.Concurrent;
using System.Reflection;
using Confluent.Kafka;

namespace Ogooreck.Kafka;

internal sealed class TrackedConsumer<TKey, TValue>(IConsumer<TKey, TValue> inner, KafkaRegistry<TKey, TValue> registry,
    int attempts)
{
    private readonly Lock gate = new();
    private readonly List<RepeatedRead<TKey, TValue>> repeatedReads = [];
    private int inside;

    public IConsumer<TKey, TValue> Inner { get; } = inner;

    public Dictionary<TopicPartition, long> Baseline { get; } = [];

    private readonly IAdminClient admin = new DependentAdminClientBuilder(inner.Handle).Build();

    private readonly ConcurrentDictionary<Task, byte> requests = new();

    public string? MemberId { get; private set; }

    public string? GroupId { get; set; }

    public void RememberMemberId() => MemberId = Inner.MemberId;

    public bool InsideConsume => Volatile.Read(ref inside) > 0;

    public IReadOnlyList<string> Topics =>
        [.. Inner.Subscription.Concat(Inner.Assignment.Select(partition => partition.Topic)).Distinct()];

    public void Entering()
    {
        RememberMemberId();
        Interlocked.Increment(ref inside);
        registry.Changed.Notify();
    }

    public void Leaving(object? consumed)
    {
        if (consumed is ConsumeResult<TKey, TValue> { IsPartitionEOF: false } result)
            Read(result);
        Interlocked.Decrement(ref inside);
        registry.Changed.Notify();
    }

    public IReadOnlyList<RepeatedRead<TKey, TValue>> TakeRepeatedReads()
    {
        lock (gate)
        {
            var taken = repeatedReads.ToArray();
            repeatedReads.Clear();
            return taken;
        }
    }

    private void Read(ConsumeResult<TKey, TValue> result)
    {
        var reads = registry.Reads.AddOrUpdate(
            new TopicPartitionOffsetKey(result.Topic, result.Partition.Value, result.Offset.Value), 1, (_, count) => count + 1);
        if (reads != attempts + 1)
            return;
        lock (gate)
            repeatedReads.Add(new RepeatedRead<TKey, TValue>(new KafkaMessage<TKey, TValue>(result.Topic, result.Message), reads));
    }

    public Task<T> Ask<T>(Func<IAdminClient, Task<T>> request)
    {
        var asked = request(admin);
        requests[asked] = 0;
        asked.ContinueWith(done => requests.TryRemove(done, out _), TaskScheduler.Default);
        return asked;
    }

    private void Dispose()
    {
        Task.WhenAll(requests.Keys).ContinueWith(_ => { }, TaskScheduler.Default).Wait();
        admin.Dispose();
    }

    public static IConsumer<TKey, TValue> Decorate(IConsumer<TKey, TValue> consumer, KafkaRegistry<TKey, TValue> registry,
        int attempts, ConcurrentQueue<TrackedConsumer<TKey, TValue>> ownConsumers)
    {
        var tracked = new TrackedConsumer<TKey, TValue>(consumer, registry, attempts);
        registry.Consumers[tracked] = 0;
        ownConsumers.Enqueue(tracked);
        var proxy = DispatchProxy.Create<IConsumer<TKey, TValue>, TrackingProxy>();
        ((TrackingProxy)(object)proxy).Initialize(tracked, registry.Consumers);
        return proxy;
    }

    private class TrackingProxy: DispatchProxy
    {
        private TrackedConsumer<TKey, TValue> tracked = null!;
        private ConcurrentDictionary<TrackedConsumer<TKey, TValue>, byte> everyConsumer = null!;

        public void Initialize(TrackedConsumer<TKey, TValue> tracked,
            ConcurrentDictionary<TrackedConsumer<TKey, TValue>, byte> everyConsumer)
        {
            this.tracked = tracked;
            this.everyConsumer = everyConsumer;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var called = targetMethod!;
            if (called.Name == nameof(IConsumer<TKey, TValue>.Consume))
            {
                tracked.Entering();
                object? consumed = null;
                try
                {
                    return consumed = called.Invoke(tracked.Inner, BindingFlags.DoNotWrapExceptions, null, args, null);
                }
                finally
                {
                    tracked.Leaving(consumed);
                }
            }

            if (called.Name is nameof(IDisposable.Dispose) or nameof(IConsumer<TKey, TValue>.Close) &&
                everyConsumer.TryRemove(tracked, out _))
                tracked.Dispose();
            return called.Invoke(tracked.Inner, BindingFlags.DoNotWrapExceptions, null, args, null);
        }
    }
}

internal sealed record RepeatedRead<TKey, TValue>(KafkaMessage<TKey, TValue> Message, int Reads);
