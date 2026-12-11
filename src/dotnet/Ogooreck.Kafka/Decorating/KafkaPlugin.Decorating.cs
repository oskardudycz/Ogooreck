using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ogooreck.API;
using Ogooreck.Assertions;

namespace Ogooreck.Kafka;

/// <summary>
/// The plugin that <see cref="KafkaPlugin.Decorating()"/> returns. It decorates the app's producer and consumer, records each message the producer sends,
/// and catches up by waiting until each consumer is back in <c>Consume</c> with its positions at the end offsets, as Java's <c>KafkaMessageBus.whenCaughtUp</c> does.
/// It works in-process only.
/// </summary>
/// <remarks>
/// It waits for the consumers the app resolves from its services, each <c>IConsumer</c> registration made with a factory or an instance, as <c>ConsumerBuilder</c> requires, and for nothing else, and it creates no topics or other resources. It works with Confluent's default consumer settings and with retries inside the loop,
/// for a consume loop that handles each message before it calls <c>Consume</c> again. A loop that hands messages to other tasks needs <see cref="CatchingUpWith(Func{CancellationToken, Task})"/>.
/// Before the first step it waits until each consumer has an assignment, has started fetching and its own consumer group is stable. Other groups on the broker are never looked at.
/// At the start of that step and of every catch-up round, it lists the members of the groups of the consumers it decorated.
/// It asks the broker through each decorated consumer's connection, so each request waits behind that consumer's open fetch, up to its <c>fetch.wait.max.ms</c> (500 ms by default). Set it low in the test app's consumers, for example to 10 ms, so catch-ups take milliseconds.
/// A member of such a group that isn't a decorated consumer fails the step, because it takes partitions the plugin can't wait for. The failure says to resolve that consumer from DI or to use <see cref="CatchingUpWith(Func{CancellationToken, Task})"/>.
/// It doesn't see consumers that use <c>Assign()</c> without a group, and a consumer that joins after a check is found by the next one.
/// A consumer the app closes or disposes is no longer waited for.
/// An app that has no consumer is not waited for, and its producer topics are not checked.
/// Run one app per test project, for example through an assembly fixture, or give each copy of the app its own group and topic names: two copies in one group split the messages.
/// Every option returns a plugin that shares this plugin's recorder, so a shared setup defines the plugin once and a test class uses an option on the same app through <c>app.With(spec =&gt; spec.Use(...))</c>.
/// </remarks>
/// <example>
/// <code>
/// public static readonly KafkaPlugin&lt;string, string&gt; Kafka = KafkaPlugin.Decorating().MessageTypes(typeof(OrderPlaced), typeof(ShipOrder));
///
/// ExpectPublishedIn(Messaging.Kafka.Published, new OrderPlaced(cartId), new ShipOrder(cartId))
/// </code>
/// </example>
public sealed partial class KafkaPlugin<TKey, TValue>: IDerivedPlugin
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);

    private readonly KafkaRegistry<TKey, TValue> registry;
    private readonly KafkaReading<TKey, TValue> reading;
    private readonly ICatchUp? catchingUpWith;
    private readonly KafkaPublishing<TKey, TValue>? publishing;
    private readonly int attempts;
    private readonly string[] waitingOnlyFor;
    private readonly string[] notWaitingAtStartFor;

    internal KafkaPlugin() : this(new KafkaRegistry<TKey, TValue>(), KafkaReading<TKey, TValue>.Default, null, null, null, 3, [], [])
    {
    }

    private KafkaPlugin(KafkaRegistry<TKey, TValue> registry, KafkaReading<TKey, TValue> reading,
        ICatchUp? catchingUpWith, object? origin, KafkaPublishing<TKey, TValue>? publishing, int attempts, string[] waitingOnlyFor,
        string[] notWaitingAtStartFor)
    {
        this.registry = registry;
        this.reading = reading;
        this.catchingUpWith = catchingUpWith;
        this.publishing = publishing;
        this.attempts = attempts;
        this.waitingOnlyFor = waitingOnlyFor;
        this.notWaitingAtStartFor = notWaitingAtStartFor;
        Origin = origin ?? this;
    }

    /// <summary>The messages the app's producer sent, for <c>ExpectPublished</c>, <c>ExpectNothingPublished</c> and <c>ExpectCausation</c>.</summary>
    /// <example>
    /// <code>
    /// ExpectPublishedIn(Messaging.Kafka.Published, new OrderPlaced(cartId))
    /// </code>
    /// </example>
    public Recorded<KafkaMessage<TKey, TValue>> Published => registry.Published;

    /// <inheritdoc />
    public object Origin { get; }

    /// <summary>Lists the message types. The type header's value matches a listed type's <c>FullName</c> first, then its <c>Name</c>.</summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.MessageTypes(typeof(OrderPlaced), typeof(ShipOrder))
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> MessageTypes(params Type[] types) =>
        With(reading: reading.With(reader => reader.MessageTypes(types)));

    /// <summary>Gives the plugin's own lookup from the type header's value to a type, returning null for an unknown one.</summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.MessageTypes(name =&gt; Type.GetType($"Shop.Events.{name}"))
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> MessageTypes(Func<string, Type?> lookupType) =>
        With(reading: reading.With(reader => reader.MessageTypes(lookupType)));

    /// <summary>Sets the app's own header names, which the plugin reads and its publisher writes.</summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.Headers(new MessageHeaders { MessageType = "message-type" })
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> Headers(MessageHeaders names) =>
        With(reading: reading.WithHeaders(names));

    /// <summary>Sets the JSON options that read the message bodies and that its publisher writes them with. The default is <see cref="JsonSerializerOptions.Web"/>.</summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.Json(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> Json(JsonSerializerOptions options) =>
        With(reading: reading.WithJson(options));

    /// <summary>
    /// Replaces the reader entirely: the function turns a recorded message into an <see cref="Observed"/>.
    /// Use it when the message value is neither a <see cref="string"/> nor a <c>byte[]</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.Read(recorded =&gt; new Observed(recorded.Message.Value, traceparent))
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> Read(Func<KafkaMessage<TKey, TValue>, Observed> read) =>
        With(reading: reading with { Custom = read });

    /// <summary>
    /// Returns a plugin that waits in your own way instead of its catch-up and its check, for apps whose consumers it can't wait for.
    /// It still waits for the consumers' assignment before the first step. Calling it again adds a wait: both run, the first one first.
    /// </summary>
    /// <example>
    /// <code>
    /// spec.Use(Messaging.Kafka.CatchingUpWith(async ct =&gt; await handledOrders.WaitFor(expected, ct)))
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> CatchingUpWith(Func<CancellationToken, Task> catchUp) =>
        CatchingUpWith(new FunctionCatchUp(catchUp));

    /// <summary>
    /// Returns a plugin that waits with your own <see cref="ICatchUp"/> instead of its catch-up and its check, for apps whose consumers it can't wait for.
    /// It reports its progress, failures and skips through the <see cref="CatchUpContext"/>. Calling it again adds a wait: both run, the first one first.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.CatchingUpWith(new TopicsDrained(admin, "shop-events"))
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> CatchingUpWith(ICatchUp catchUp) =>
        With(catchingUpWith: catchingUpWith is null ? catchUp : new Sequence(catchingUpWith, catchUp));

    /// <summary>
    /// Returns a plugin that fails the step once the app's consumers read the same record more than <paramref name="attempts"/> times,
    /// for example a consumer that seeks back to a record it can't handle. The default is 3 attempts.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.ConsumerFailsAfter(attempts: 5)
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> ConsumerFailsAfter(int attempts) =>
        new(registry, reading, catchingUpWith, Origin, publishing, attempts, waitingOnlyFor, notWaitingAtStartFor);

    /// <summary>
    /// Returns a plugin that waits after each step only for the consumers of the consumer groups you name, for a test that doesn't need the others to catch up.
    /// The plugin fails to start when none of the app's consumers is in a named group.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.WaitingOnlyFor("shop-shipping")
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> WaitingOnlyFor(params string[] groups) =>
        new(registry, reading, catchingUpWith, Origin, publishing, attempts, [.. waitingOnlyFor, .. groups], notWaitingAtStartFor);

    /// <summary>
    /// Returns a plugin that does not wait at startup for consumers subscribed to <paramref name="topics"/>,
    /// for apps whose topics are created later by another app. Catch-up waits for those consumers once they join.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.NotWaitingAtStartFor("orders")
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> NotWaitingAtStartFor(params string[] topics) =>
        new(registry, reading, catchingUpWith, Origin, publishing, attempts, waitingOnlyFor, [.. notWaitingAtStartFor, .. topics]);

    /// <summary>
    /// Checks that the consumers of <paramref name="group"/> failed on <paramref name="message"/> after the When step: they read it more times than <see cref="ConsumerFailsAfter"/> allows.
    /// The step then doesn't fail on it.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.ExpectConsumerGroupFailure("shop-shipping", new OrderPlaced(cartId))
    /// </code>
    /// </example>
    public Expectation ExpectConsumerGroupFailure(string group, object message) =>
        ApiSpecification.ExpectConsumerFailure(message, ConsumerOf(group));

    /// <summary>Checks that a consumer failed on <paramref name="message"/> after the When step, as <c>ApiSpecification.ExpectConsumerFailure</c> does.</summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.ExpectConsumerFailure(new OrderPlaced(cartId))
    /// </code>
    /// </example>
    public Expectation ExpectConsumerFailure(object message) => ApiSpecification.ExpectConsumerFailure(message);

    /// <inheritdoc />
    public void Register(SpecificationPluginRegistration registration)
    {
        var run = new Run(this, registration);
        registration.Services(run.Decorate).Starting(new Assignment(run));
        if (publishing is not null)
            registration.Publishing(async (request, ct) =>
            {
                await using var scope = registration.AppServices.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var publisher = services.GetService<IMessagePublisher>() ?? new KafkaPublisher<TKey, TValue>(
                    services.GetRequiredService<IProducer<TKey, TValue>>(), publishing, reading);
                await publisher.Publish(request, ct);
            });
        registration.Recording(Published, reading.Read, catchingUpWith ?? run);
    }

    private KafkaPlugin<TKey, TValue> With(KafkaReading<TKey, TValue>? reading = null, ICatchUp? catchingUpWith = null,
        KafkaPublishing<TKey, TValue>? publishing = null) =>
        new(registry, reading ?? this.reading, catchingUpWith ?? this.catchingUpWith, Origin, publishing ?? this.publishing,
            attempts, waitingOnlyFor, notWaitingAtStartFor);

    private static string ConsumerOf(string group) => $"Kafka consumer group {group}";

    private sealed class FunctionCatchUp(Func<CancellationToken, Task> catchUp): ICatchUp
    {
        public Task CatchUp(CatchUpContext context) => catchUp(context.Token);
    }

    private sealed class Sequence(ICatchUp first, ICatchUp second): ICatchUp
    {
        public async Task CatchUp(CatchUpContext context)
        {
            await first.CatchUp(context);
            await second.CatchUp(context);
        }
    }

    private sealed class Assignment(Run run): ICatchUp
    {
        public Task CatchUp(CatchUpContext context) => run.Start(context);
    }

    private sealed class Run(KafkaPlugin<TKey, TValue> plugin, SpecificationPluginRegistration registration): ICatchUp
    {
        private TrackedConsumer<TKey, TValue>[] Consumers =>
        [
            .. registration.AppServices.GetRequiredKeyedService<ConcurrentQueue<TrackedConsumer<TKey, TValue>>>(plugin.Origin)
                .Where(plugin.registry.Consumers.ContainsKey)
        ];

        public void Decorate(IServiceCollection services)
        {
            var producer = IsRegistered<IProducer<TKey, TValue>>(services);
            var consumer = IsRegistered<IConsumer<TKey, TValue>>(services);
            if (!producer && !consumer)
                throw new InvalidOperationException(
                    $"KafkaPlugin.Decorating found no registration of {typeof(IProducer<TKey, TValue>)} or {typeof(IConsumer<TKey, TValue>)}: the app must register at least one of them for the plugin to decorate.");

            var consumers = new ConcurrentQueue<TrackedConsumer<TKey, TValue>>();
            services.AddKeyedSingleton(plugin.Origin, consumers);
            if (producer)
                services.Decorate<IProducer<TKey, TValue>>(inner =>
                    CallRecorder.Wrap(inner, nameof(IProducer<TKey, TValue>.ProduceAsync), Record, plugin.registry.Order,
                        arguments => plugin.reading.TraceparentOf((Message<TKey, TValue>)arguments[1]!)));
            if (plugin.publishing is { } publishing)
                services.TryAddScoped<IKafkaPublisher>(provider => new KafkaPublisher<TKey, TValue>(
                    provider.GetRequiredService<IProducer<TKey, TValue>>(), publishing, plugin.reading));
            if (consumer)
                DecorateEachConsumer(services, consumers);
        }

        public async Task Start(CatchUpContext context)
        {
            var own = Consumers.Where(consumer => !IsDeferredAtStart(consumer)).ToArray();
            if (own.Length == 0)
                return;

            await WaitUntilReady(own, context);
            if (plugin.catchingUpWith is null)
                await CheckForOutsiders(own, own[0], context).WaitAsync(context.Token);
            CheckWaitingOnlyFor(own);
        }

        private async Task WaitUntilReady(TrackedConsumer<TKey, TValue>[] own, CatchUpContext context)
        {
            using (var waiting = KafkaTracing.Source.StartActivity("Kafka wait for the consumers' assignment and fetching")!)
            {
                string? last = null;
                while (true)
                {
                    foreach (var consumer in own)
                        consumer.RememberMemberId();
                    ConsumerGroupDescription[] groups = own.Any(consumer => string.IsNullOrEmpty(consumer.MemberId))
                        ? []
                        : [.. OwnGroups(own, await own[0].Ask(admin => KafkaGroups.DescribeActive(admin, registration.Deadline)).WaitAsync(context.Token))];
                    foreach (var group in groups)
                        Report(context, group, ProblemOf(own, group));
                    var found = NotAssigned(own) ?? NotFetching(own) ?? Rebalancing(groups);
                    if (found is null)
                        break;
                    if (found != last)
                        waiting.AddEvent(new ActivityEvent(last = found));
                    await Task.Delay(PollInterval, registration.Clock, context.Token);
                }
            }
            using (KafkaTracing.Source.StartActivity("Kafka read the end offsets"))
                foreach (var consumer in own)
                {
                    foreach (var (partition, end) in await EndOffsets(consumer).WaitAsync(context.Token))
                        consumer.Baseline[partition] = end;
                }
        }

        public async Task CatchUp(CatchUpContext context)
        {
            var own = await Joined(Consumers, context);
            if (own.Length == 0)
                return;

            var waited = own.Where(consumer => plugin.waitingOnlyFor.Length == 0 || plugin.waitingOnlyFor.Contains(consumer.GroupId))
                .ToArray();
            foreach (var group in waited.GroupBy(consumer => consumer.GroupId!))
                context.NotCaughtUp(ConsumerOf(group.Key), group.Any(consumer => !consumer.InsideConsume)
                    ? Report([.. group], CachedEnds([.. group]))
                    : "the broker did not answer the end offsets request");

            var ends = new Dictionary<TrackedConsumer<TKey, TValue>, Dictionary<TopicPartition, long>>();
            using (KafkaTracing.Source.StartActivity("Kafka read the end offsets"))
                foreach (var consumer in waited)
                    ends[consumer] = await EndOffsets(consumer).WaitAsync(context.Token);
            await CheckForOutsiders(own, waited[0], context).WaitAsync(context.Token);
            foreach (var consumer in waited)
                foreach (var (partition, end) in ends[consumer])
                    consumer.Baseline.TryAdd(partition, end);

            using var waiting = KafkaTracing.Source.StartActivity("Kafka wait for the consumers to catch up");
            for (var changed = plugin.registry.Changed.Next; AnyBehind(waited, ends, context); changed = plugin.registry.Changed.Next)
                await changed.WaitAsync(context.Token);
        }

        private bool AnyBehind(TrackedConsumer<TKey, TValue>[] waited,
            Dictionary<TrackedConsumer<TKey, TValue>, Dictionary<TopicPartition, long>> ends, CatchUpContext context)
        {
            foreach (var consumer in waited)
                foreach (var repeated in consumer.TakeRepeatedReads())
                    context.Failed(ConsumerOf(consumer.GroupId!), plugin.reading.Read(repeated.Message),
                        new InvalidOperationException($"read {repeated.Reads} times"));

            var anyBehind = false;
            foreach (var group in waited.GroupBy(consumer => consumer.GroupId!))
            {
                var report = Report([.. group], ends);
                if (report.Length == 0)
                    context.CaughtUp(ConsumerOf(group.Key));
                else
                {
                    anyBehind = true;
                    context.NotCaughtUp(ConsumerOf(group.Key), report);
                }
            }
            return anyBehind;
        }

        private bool IsDeferredAtStart(TrackedConsumer<TKey, TValue> consumer) =>
            consumer.Topics.Any(topic => plugin.notWaitingAtStartFor.Contains(topic));

        private void CheckWaitingOnlyFor(TrackedConsumer<TKey, TValue>[] own)
        {
            var groups = own.Select(consumer => consumer.GroupId).Distinct().ToArray();
            var missing = plugin.waitingOnlyFor.Where(group => !groups.Contains(group)).ToArray();
            if (missing.Length > 0)
                throw new InvalidOperationException(
                    $"Kafka plugin: WaitingOnlyFor names group {string.Join(", ", missing)}, but the app's consumers are in: {string.Join(", ", groups)}.");
        }

        private void Record(object?[] arguments)
        {
            var topic = arguments[0] is TopicPartition partition ? partition.Topic : (string)arguments[0]!;
            plugin.registry.Published.Add(new KafkaMessage<TKey, TValue>(topic, (Message<TKey, TValue>)arguments[1]!));
        }

        private async Task CheckForOutsiders(TrackedConsumer<TKey, TValue>[] own, TrackedConsumer<TKey, TValue> asking,
            CatchUpContext context)
        {
            using var checking = KafkaTracing.Source.StartActivity("Kafka check the consumer groups for other members");
            var known = RememberedMemberIds();
            var groups = OwnGroups(own,
                await asking.Ask(admin => KafkaGroups.Describe(admin, [.. own.Select(consumer => consumer.GroupId!).Distinct()], registration.Deadline)));
            known.UnionWith(RememberedMemberIds());

            foreach (var group in groups)
                foreach (var member in group.Members.Where(member => !known.Contains(member.ConsumerId)))
                    throw new AssertionException(
                        $"Consumer group {group.GroupId} has a member (client {member.ClientId}, member id {member.ConsumerId}) that isn't a consumer the Kafka plugin decorated, so it takes partitions Ogooreck can't wait for. Resolve that consumer from DI, so the plugin wraps it, or configure the Kafka plugin with .CatchingUpWith(...) with your own wait.");
        }

        private HashSet<string?> RememberedMemberIds()
        {
            var ids = new HashSet<string?>();
            foreach (var consumer in plugin.registry.Consumers.Keys)
            {
                consumer.RememberMemberId();
                ids.Add(consumer.MemberId);
            }

            return ids;
        }

        private async Task<TrackedConsumer<TKey, TValue>[]> Joined(TrackedConsumer<TKey, TValue>[] consumers,
            CatchUpContext context)
        {
            var deferred = consumers.Where(consumer => consumer.GroupId is null && IsDeferredAtStart(consumer)).ToArray();
            if (deferred.Length > 0)
            {
                var existing = await deferred[0]
                    .Ask(admin => Task.Run(() => KafkaGroups.ExistingTopics(admin, registration.Deadline)))
                    .WaitAsync(context.Token);
                var available = deferred.Where(consumer => consumer.Topics.All(existing.Contains)).ToArray();
                if (available.Length > 0)
                    await WaitUntilReady(available, context);
            }

            foreach (var consumer in consumers)
                consumer.RememberMemberId();
            var joinedLater = consumers.Where(consumer => consumer.GroupId is null && !string.IsNullOrEmpty(consumer.MemberId))
                .ToArray();
            if (joinedLater.Length > 0)
                OwnGroups(joinedLater,
                    await joinedLater[0].Ask(admin => KafkaGroups.DescribeActive(admin, registration.Deadline)).WaitAsync(context.Token));
            return [.. consumers.Where(consumer => consumer.GroupId is not null)];
        }

        private static ConsumerGroupDescription[] OwnGroups(TrackedConsumer<TKey, TValue>[] own,
            IReadOnlyList<ConsumerGroupDescription> groups)
        {
            var memberships = (from grouped in groups
                               from member in grouped.Members
                               from consumer in own
                               where consumer.MemberId == member.ConsumerId
                               select (Consumer: consumer, Group: grouped)).ToArray();
            foreach (var (consumer, group) in memberships)
                consumer.GroupId = group.GroupId;
            return [.. memberships.Select(membership => membership.Group).Distinct()];
        }

        private void DecorateEachConsumer(IServiceCollection services, ConcurrentQueue<TrackedConsumer<TKey, TValue>> consumers)
        {
            for (var index = 0; index < services.Count; index++)
            {
                var original = services[index];
                if (!original.IsKeyedService && original.ServiceType == typeof(IConsumer<TKey, TValue>))
                    services[index] = new ServiceDescriptor(typeof(IConsumer<TKey, TValue>), provider =>
                        TrackedConsumer<TKey, TValue>.Decorate(Resolve(original, provider), plugin.registry, plugin.attempts, consumers),
                        original.Lifetime);
            }
        }

        private static IConsumer<TKey, TValue> Resolve(ServiceDescriptor original, IServiceProvider provider) =>
            (IConsumer<TKey, TValue>)(original.ImplementationInstance ?? original.ImplementationFactory!(provider));

        private static bool IsRegistered<TService>(IServiceCollection services) =>
            services.Any(descriptor => descriptor.ServiceType == typeof(TService) && !descriptor.IsKeyedService);

        private static string? NotAssigned(TrackedConsumer<TKey, TValue>[] own) =>
            own.Where(consumer => consumer.Inner.Assignment.Count == 0)
                .Select(consumer => $"the Kafka consumer of topics [{string.Join(", ", consumer.Topics)}] has no partitions assigned")
                .FirstOrDefault();

        private static string? NotFetching(TrackedConsumer<TKey, TValue>[] own) =>
            own.Where(consumer => consumer.Inner.Assignment.Any(partition =>
                    consumer.Inner.GetWatermarkOffsets(partition).High == Offset.Unset))
                .Select(consumer => $"the Kafka consumer of topics [{string.Join(", ", consumer.Topics)}] has not started fetching its partitions")
                .FirstOrDefault();

        private static string? Rebalancing(IEnumerable<ConsumerGroupDescription> groups) =>
            groups.Where(group => KafkaGroupReadiness.IsRebalancing(group.State)).Select(group => $"the consumer group {group.GroupId} is still rebalancing").FirstOrDefault();

        private static string? ProblemOf(TrackedConsumer<TKey, TValue>[] own, ConsumerGroupDescription group)
        {
            var members = own.Where(consumer => group.Members.Any(member => member.ConsumerId == consumer.MemberId)).ToArray();
            return KafkaGroupReadiness.ProblemOf(NotAssigned(members) is null, NotFetching(members) is null, group.State);
        }

        private static void Report(CatchUpContext context, ConsumerGroupDescription group, string? problem)
        {
            var consumer = $"Kafka consumer group {group.GroupId}";
            if (problem is null)
                context.CaughtUp(consumer);
            else
                context.NotCaughtUp(consumer, problem);
        }

        private static Dictionary<TrackedConsumer<TKey, TValue>, Dictionary<TopicPartition, long>> CachedEnds(
            TrackedConsumer<TKey, TValue>[] own) =>
            own.ToDictionary(consumer => consumer, consumer => consumer.Inner.Assignment.ToDictionary(
                partition => partition, partition => consumer.Inner.GetWatermarkOffsets(partition).High.Value));

        private static bool IsBehind(TrackedConsumer<TKey, TValue> consumer, Dictionary<TopicPartition, long> ends) =>
            !consumer.InsideConsume || ends.Any(entry => consumer.Inner.Position(entry.Key) == Offset.Unset
                ? entry.Value != consumer.Baseline.GetValueOrDefault(entry.Key, entry.Value)
                : consumer.Inner.Position(entry.Key).Value < entry.Value);

        private static string Report(TrackedConsumer<TKey, TValue>[] own,
            Dictionary<TrackedConsumer<TKey, TValue>, Dictionary<TopicPartition, long>> ends) =>
            string.Join("; ", own.Where(consumer => IsBehind(consumer, ends[consumer])).Select(consumer =>
                $"the consumer of topics [{string.Join(", ", consumer.Topics)}] has not caught up (inside Consume: {consumer.InsideConsume}): {string.Join("; ", ends[consumer].Select(entry => Describe(consumer, entry.Key, entry.Value)))}"));

        private static string Describe(TrackedConsumer<TKey, TValue> consumer, TopicPartition partition, long end)
        {
            var position = consumer.Inner.Position(partition);
            return $"{partition.Topic} partition {partition.Partition.Value} position {(position == Offset.Unset ? "unset" : position.Value)}, end offset {end}";
        }

        private Task<Dictionary<TopicPartition, long>> EndOffsets(TrackedConsumer<TKey, TValue> consumer) =>
            consumer.Ask(admin => KafkaGroups.EndOffsets(admin, consumer.Inner.Assignment, registration.Deadline));
    }
}
