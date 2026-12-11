using System.Text.Json;
using Ogooreck.API;

namespace Ogooreck.RabbitMQ;

/// <summary>
/// The plugin that <see cref="RabbitMQPlugin.Consuming(string, string[])"/> returns: a test-side consumer bound to the given exchanges with a temporary exclusive queue,
/// recording every message routed to them, for apps that run out of process.
/// The caller owns it and disposes it, which stops its consumer and deletes its temporary queue.
/// </summary>
/// <remarks>
/// Without <see cref="QuietFor"/> or <see cref="WaitingForQueues"/>, it has no catch-up and checks published messages as they arrive.
/// Add <see cref="QuietFor"/> or <see cref="WaitingForQueues"/> to wait until the broker is quiet after each step, so <c>ExpectNothingPublished</c> and exact <c>ExpectPublished</c> / <c>ExpectPublishedInAnyOrder</c> work out of process.
/// Every option returns a plugin that shares this plugin's recorder and consumer.
/// </remarks>
/// <example>
/// <code>
/// await using var rabbit = RabbitMQPlugin.Consuming(async () =&gt; await app.GetConnectionStringAsync("rabbitmq"), ["shop"])
///     .MessageTypes(typeof(OrderPlaced))
///     .QuietFor(TimeSpan.FromMilliseconds(200));
/// </code>
/// </example>
public sealed class RabbitMQConsumingPlugin: IDerivedPlugin, IAsyncDisposable
{
    private static readonly TimeSpan DefaultQuietPeriod = TimeSpan.FromMilliseconds(200);

    private readonly RabbitMQConsumption consumption;
    private readonly PluginSettings settings;
    private readonly TimeSpan? quietFor;
    private readonly string[] queues;

    internal RabbitMQConsumingPlugin(RabbitMQConsumption consumption) : this(consumption, new PluginSettings(), null, [], null)
    {
    }

    private RabbitMQConsumingPlugin(RabbitMQConsumption consumption, PluginSettings settings, TimeSpan? quietFor,
        string[] queues, object? origin)
    {
        this.consumption = consumption;
        this.settings = settings;
        this.quietFor = quietFor;
        this.queues = queues;
        Origin = origin ?? this;
    }

    /// <summary>The messages the consumer received, for <c>ExpectPublished</c>, <c>ExpectPublishedInAnyOrder</c>, <c>ExpectNothingPublished</c> and <c>ExpectCausation</c>.</summary>
    /// <example>
    /// <code>
    /// ExpectPublishedIn(rabbit.Published, new OrderPlaced(orderId))
    /// </code>
    /// </example>
    public Recorded<RabbitMQMessage> Published => consumption.Published;

    /// <inheritdoc />
    public object Origin { get; }

    /// <summary>Lists the message types. The type header's value matches a listed type's <c>FullName</c> first, then its <c>Name</c>.</summary>
    /// <example>
    /// <code>
    /// rabbit.MessageTypes(typeof(OrderPlaced), typeof(ShipOrder))
    /// </code>
    /// </example>
    public RabbitMQConsumingPlugin MessageTypes(params Type[] types) =>
        With(settings: settings with { Reader = settings.Reader.MessageTypes(types) });

    /// <summary>Gives the plugin's own lookup from the type header's value to a type, returning null for an unknown one.</summary>
    /// <example>
    /// <code>
    /// rabbit.MessageTypes(name =&gt; Type.GetType($"Shop.Events.{name}"))
    /// </code>
    /// </example>
    public RabbitMQConsumingPlugin MessageTypes(Func<string, Type?> lookupType) =>
        With(settings: settings with { Reader = settings.Reader.MessageTypes(lookupType) });

    /// <summary>Sets the app's own header names.</summary>
    /// <example>
    /// <code>
    /// rabbit.Headers(new MessageHeaders { MessageType = "message-type" })
    /// </code>
    /// </example>
    public RabbitMQConsumingPlugin Headers(MessageHeaders names) =>
        With(settings: settings with { Reader = settings.Reader.Headers(names), Headers = names });

    /// <summary>Sets the JSON options that read the message bodies. The default is <see cref="JsonSerializerOptions.Web"/>.</summary>
    /// <example>
    /// <code>
    /// rabbit.Json(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })
    /// </code>
    /// </example>
    public RabbitMQConsumingPlugin Json(JsonSerializerOptions options) =>
        With(settings: settings with { Reader = settings.Reader.Json(options), Json = options });

    /// <summary>Replaces the reader entirely: the function turns a recorded message into an <see cref="Observed"/>.</summary>
    /// <example>
    /// <code>
    /// rabbit.Read(message =&gt; new Observed(Decode(message.Body), null))
    /// </code>
    /// </example>
    public RabbitMQConsumingPlugin Read(Func<RabbitMQMessage, Observed> read) =>
        With(settings: settings with { Read = read });

    /// <summary>
    /// Enables idle catch-up after each step: waits until no new message arrives on the bound exchanges
    /// (and every queue named with <see cref="WaitingForQueues"/> has zero ready messages) for <paramref name="period"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// rabbit.QuietFor(TimeSpan.FromMilliseconds(200))
    /// </code>
    /// </example>
    public RabbitMQConsumingPlugin QuietFor(TimeSpan period) => With(quietFor: period);

    /// <summary>
    /// Enables idle catch-up after each step and waits until each listed RabbitMQ queue has zero ready messages
    /// and the exchanges stay quiet (for 200 ms by default, or the period passed to <see cref="QuietFor"/>).
    /// </summary>
    /// <example>
    /// <code>
    /// rabbit.WaitingForQueues("shipping", "notifications")
    /// </code>
    /// </example>
    public RabbitMQConsumingPlugin WaitingForQueues(params string[] waitedQueues) =>
        With(quietFor: quietFor ?? DefaultQuietPeriod, queues: [.. queues, .. waitedQueues]);

    /// <inheritdoc />
    public void Register(SpecificationPluginRegistration registration)
    {
        if (quietFor is { } period)
            registration.Recording(Published, Observe,
                new QuietCatchUp<RabbitMQMessage>(Published, () => registration.Clock, period,
                    queues.Length == 0 ? null : context => consumption.IsQuiet(queues, context)));
        else
            registration.Recording(Published, Observe);
        registration.Starting(new Start(consumption));
    }

    /// <summary>Stops the consumer and closes its connection, deleting its temporary queue.</summary>
    /// <example>
    /// <code>
    /// await rabbit.DisposeAsync();
    /// </code>
    /// </example>
    public ValueTask DisposeAsync() => consumption.DisposeAsync();

    private RabbitMQConsumingPlugin With(PluginSettings? settings = null, TimeSpan? quietFor = null, string[]? queues = null) =>
        new(consumption, settings ?? this.settings, quietFor ?? this.quietFor, queues ?? this.queues, Origin);

    private Observed Observe(RabbitMQMessage message) =>
        settings.Read?.Invoke(message)
        ?? settings.Reader.Read(name => HostState.HeaderOf(message.Properties, name), message.Body);

    private sealed class Start(RabbitMQConsumption consumption): ICatchUp
    {
        public Task CatchUp(CatchUpContext context) => consumption.Start(context);
    }
}
