using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ogooreck.API;
using RabbitMQ.Client;

namespace Ogooreck.RabbitMQ;

/// <summary>
/// Plugins RabbitMQ into a specification: it decorates the app's <see cref="IConnection"/>, the channels it creates and the consumers registered on them,
/// records each message the app publishes, and catches up with a probe message per consumed queue, so a step ends when the consumers are done with its messages.
/// It works in-process only, and the app must register its <see cref="IConnection"/> in the service collection.
/// </summary>
/// <remarks>
/// Catch-up publishes a probe with the <c>catchUpProbe</c> header to each queue the app consumes. The decorated consumer acknowledges it when the consumer uses manual acknowledgement,
/// and never passes it to the app's handler. A probe counts when every lower delivery tag on its channel is done, no handler runs and no requeue is pending,
/// so it holds with <c>ConsumerDispatchConcurrency</c> above 1 and with nack-and-requeue retries, including a <c>multiple</c> nack, which counts each requeued delivery. It can't see retries that go through dead-letter exchanges.
/// At the start of every round it passively declares each consumed queue and fails the step when it has more consumers than the decorated ones, because another consumer can take the probe.
/// It checks only the queues its decorated consumers read, and never looks at queues that only other consumers read.
/// Each copy of the app a test project starts runs its own consumers, so two copies on one queue split the messages: run one app per test project, or give each copy its own queue names.
/// A test project usually holds one plugin in a static field. Every option returns a new plugin that shares <see cref="Published"/>, so a test class uses an option on the same app through <c>app.With(spec =&gt; spec.Use(...))</c>.
/// </remarks>
/// <example>
/// <code>
/// public static class Messaging
/// {
///     public static readonly RabbitMQPlugin RabbitMQ = RabbitMQPlugin.Decorating();
/// }
///
/// public class ShopApi(): ApiSpecification&lt;Program&gt;(spec =&gt; spec.Use(Messaging.RabbitMQ));
///
/// ExpectPublishedIn(Messaging.RabbitMQ.Published, new OrderPlaced(orderId), new ShipOrder(orderId))
/// </code>
/// </example>
public sealed partial class RabbitMQPlugin: IDerivedPlugin
{
    private readonly CallOrder order;
    private readonly PluginSettings settings;

    private RabbitMQPlugin(Recorded<RabbitMQMessage> published, CallOrder order, PluginSettings settings, object? origin)
    {
        Published = published;
        this.order = order;
        this.settings = settings;
        Origin = origin ?? this;
    }

    /// <summary>The messages the app published, for <c>ExpectPublished</c>, <c>ExpectNothingPublished</c> and <c>ExpectCausation</c>.</summary>
    /// <example>
    /// <code>
    /// ExpectPublishedIn(Messaging.RabbitMQ.Published, new OrderPlaced(orderId))
    /// </code>
    /// </example>
    public Recorded<RabbitMQMessage> Published { get; }

    /// <inheritdoc />
    public object Origin { get; }

    /// <summary>Creates a plugin that decorates the app's <see cref="IConnection"/>, reading messages with the recommended headers, see <see cref="MessageHeaders"/>.</summary>
    /// <example>
    /// <code>
    /// public static readonly RabbitMQPlugin RabbitMQ = RabbitMQPlugin.Decorating();
    /// </code>
    /// </example>
    public static RabbitMQPlugin Decorating() =>
        new(new Recorded<RabbitMQMessage>(), new CallOrder(), new PluginSettings(), null);

    /// <summary>
    /// Creates a plugin that connects to RabbitMQ on its own, binds a temporary exclusive queue to <paramref name="exchanges"/>
    /// and records every message routed to them, for apps that run out of process. Dispose the returned plugin when the tests are done.
    /// </summary>
    /// <example>
    /// <code>
    /// await using var rabbit = RabbitMQPlugin.Consuming(connectionString, "shop").MessageTypes(typeof(OrderPlaced));
    /// </code>
    /// </example>
    public static RabbitMQConsumingPlugin Consuming(string connectionString, params string[] exchanges) =>
        Consuming(() => Task.FromResult(connectionString), exchanges);

    /// <summary>
    /// Creates a plugin that resolves the connection string when the first step starts, binds a temporary exclusive queue to <paramref name="exchanges"/>
    /// and records every message routed to them, for apps that run out of process such as Aspire. Dispose the returned plugin when the tests are done.
    /// </summary>
    /// <example>
    /// <code>
    /// await using var rabbit = RabbitMQPlugin.Consuming(async () =&gt; await app.GetConnectionStringAsync("rabbitmq"), "shop")
    ///     .MessageTypes(typeof(OrderPlaced));
    /// </code>
    /// </example>
    public static RabbitMQConsumingPlugin Consuming(Func<Task<string>> connectionString, params string[] exchanges) =>
        new(new RabbitMQConsumption(connectionString, exchanges));

    /// <summary>Returns a plugin that shares <see cref="Published"/> and finds the message types by the type header's <c>FullName</c>, then <c>Name</c>.</summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.MessageTypes(typeof(OrderPlaced), typeof(ShipOrder))
    /// </code>
    /// </example>
    public RabbitMQPlugin MessageTypes(params Type[] types) =>
        With(settings with { Reader = settings.Reader.MessageTypes(types) });

    /// <summary>Returns a plugin that shares <see cref="Published"/> and finds the message types with your own lookup from the type header's value.</summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.MessageTypes(name =&gt; Type.GetType($"Shop.Events.{name}"))
    /// </code>
    /// </example>
    public RabbitMQPlugin MessageTypes(Func<string, Type?> lookupType) =>
        With(settings with { Reader = settings.Reader.MessageTypes(lookupType) });

    /// <summary>Returns a plugin that shares <see cref="Published"/>, reads the app's own header names and publishes with them.</summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.Headers(new MessageHeaders { MessageType = "message-type" })
    /// </code>
    /// </example>
    public RabbitMQPlugin Headers(MessageHeaders names) => With(settings with { Reader = settings.Reader.Headers(names), Headers = names });

    /// <summary>Returns a plugin that shares <see cref="Published"/>, reads the body with the app's JSON options and publishes with them. The default is <see cref="JsonSerializerOptions.Web"/>.</summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.Json(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })
    /// </code>
    /// </example>
    public RabbitMQPlugin Json(JsonSerializerOptions options) => With(settings with { Reader = settings.Reader.Json(options), Json = options });

    /// <summary>Returns a plugin that shares <see cref="Published"/> and reads each message with your own function, replacing the header reader.</summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.Read(message =&gt; new Observed(Decode(message.Body), null))
    /// </code>
    /// </example>
    public RabbitMQPlugin Read(Func<RabbitMQMessage, Observed> read) => With(settings with { Read = read });

    /// <summary>
    /// Returns a plugin that shares <see cref="Published"/> and replaces its catch-up and its check for consumers with your own wait, for apps whose consumers it can't track.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.CatchingUpWith(ct =&gt; WaitUntilTheQueuesAreEmpty(ct))
    /// </code>
    /// </example>
    public RabbitMQPlugin CatchingUpWith(Func<CancellationToken, Task> catchUp) =>
        CatchingUpWith(new FunctionCatchUp(catchUp));

    /// <summary>
    /// Returns a plugin that shares <see cref="Published"/> and replaces its catch-up and its check for consumers with your own <see cref="ICatchUp"/>,
    /// which reports its progress, failures and skips through the <see cref="CatchUpContext"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.CatchingUpWith(new QueuesEmpty(broker, "shipping"))
    /// </code>
    /// </example>
    public RabbitMQPlugin CatchingUpWith(ICatchUp catchUp) => With(settings with { CatchUp = catchUp });

    /// <summary>
    /// Returns a plugin that shares <see cref="Published"/> and fails the step once RabbitMQ delivers a message more than <paramref name="attempts"/> times to a queue's consumers,
    /// with the handler's last exception, or "delivered 4 times" when it only nacked or rejected the message with requeue. The default is 3 attempts.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.ConsumerFailsAfter(attempts: 5)
    /// </code>
    /// </example>
    public RabbitMQPlugin ConsumerFailsAfter(int attempts) => With(settings with { Attempts = attempts });

    /// <summary>
    /// Returns a plugin that shares <see cref="Published"/> and waits after each step only for the consumers of the queues you name, for a test that doesn't need the others to catch up.
    /// The first step fails when the app consumes none of the named queues.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.WaitingOnlyFor("shipping")
    /// </code>
    /// </example>
    public RabbitMQPlugin WaitingOnlyFor(params string[] queues) =>
        With(settings with { WaitingOnlyFor = [.. settings.WaitingOnlyFor, .. queues] });

    /// <summary>
    /// Checks that the consumers of <paramref name="queue"/> failed on <paramref name="message"/> after the When step: RabbitMQ delivered it more times than <see cref="ConsumerFailsAfter"/> allows.
    /// The step then doesn't fail on it.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.ExpectQueueConsumerFailure("shipping", new ShipOrder(orderId))
    /// </code>
    /// </example>
    public Expectation ExpectQueueConsumerFailure(string queue, object message) =>
        ApiSpecification.ExpectConsumerFailure(message, RabbitMQCatchUp.ConsumerOf(queue));

    /// <summary>Checks that the consumers of <paramref name="queue"/> rejected or nacked <paramref name="message"/> without requeue after the When step.</summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.ExpectQueueConsumerRejected("shipping", new ShipOrder(orderId))
    /// </code>
    /// </example>
    public Expectation ExpectQueueConsumerRejected(string queue, object message) =>
        ApiSpecification.ExpectConsumerSkip(message, RabbitMQCatchUp.ConsumerOf(queue));

    /// <summary>Checks that a consumer failed on <paramref name="message"/> after the When step, as <c>ApiSpecification.ExpectConsumerFailure</c> does.</summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.ExpectConsumerFailure(new ShipOrder(orderId))
    /// </code>
    /// </example>
    public Expectation ExpectConsumerFailure(object message) => ApiSpecification.ExpectConsumerFailure(message);

    /// <summary>Checks that a consumer skipped <paramref name="message"/> after the When step, as <c>ApiSpecification.ExpectConsumerSkip</c> does.</summary>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.ExpectConsumerSkip(new ShipOrder(orderId))
    /// </code>
    /// </example>
    public Expectation ExpectConsumerSkip(object message) => ApiSpecification.ExpectConsumerSkip(message);

    /// <inheritdoc />
    public void Register(SpecificationPluginRegistration registration)
    {
        registration.Services(services =>
        {
            var host = new HostState(Published, order, settings.Attempts, settings.Headers);
            services.AddKeyedSingleton(Origin, host);
            services.Decorate<IConnection>(host.Decorate);
            if (settings.Publishing is { } publishing)
                services.TryAddScoped<IRabbitMQPublisher>(provider =>
                    new RabbitMQPublisher(provider.GetRequiredService<IConnection>(), publishing, settings));
        });
        registration.Recording(Published, Observe,
            settings.CatchUp ?? new RabbitMQCatchUp(registration, Origin, settings.WaitingOnlyFor, Observe));
        if (settings.WaitingOnlyFor.Length > 0)
            registration.Starting(_ => CheckWaitingOnlyFor(registration.AppServices.GetRequiredKeyedService<HostState>(Origin)));
        if (settings.Publishing is { } publishing)
            registration.Publishing(async (request, ct) =>
            {
                await using var scope = registration.AppServices.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var publisher = services.GetService<IMessagePublisher>()
                                ?? new RabbitMQPublisher(services.GetRequiredService<IConnection>(), publishing, settings);
                await publisher.Publish(request, ct);
            });
    }

    private Task CheckWaitingOnlyFor(HostState host)
    {
        var consumed = host.ConsumedQueues;
        var missing = settings.WaitingOnlyFor.Where(queue => !consumed.Contains(queue)).ToArray();
        return missing.Length == 0
            ? Task.CompletedTask
            : throw new InvalidOperationException(
                $"RabbitMQ plugin: WaitingOnlyFor names queue {string.Join(", ", missing)}, but the app consumes only: {string.Join(", ", consumed)}.");
    }

    private RabbitMQPlugin With(PluginSettings changed) => new(Published, order, changed, Origin);

    private Observed Observe(RabbitMQMessage message) =>
        settings.Read?.Invoke(message)
        ?? settings.Reader.Read(name => HostState.HeaderOf(message.Properties, name), message.Body);

    private sealed class FunctionCatchUp(Func<CancellationToken, Task> catchUp): ICatchUp
    {
        public Task CatchUp(CatchUpContext context) => catchUp(context.Token);
    }
}
