using System.Text.Json;
using Ogooreck.API;

namespace Ogooreck.Kafka;

/// <summary>
/// The plugin that <see cref="KafkaPlugin.Consuming"/> returns: a test-side consumer that records the messages on the given topics, for apps that run out of process.
/// The caller owns it and disposes it, which stops its consumer.
/// </summary>
/// <remarks>
/// Without <see cref="QuietFor"/> or <see cref="WaitingForGroups"/>, it has no catch-up and checks published messages as they arrive.
/// Add <see cref="QuietFor"/> or <see cref="WaitingForGroups"/> to wait until the broker is quiet after each step, so <c>ExpectNothingPublished</c> and exact <c>ExpectPublished</c> / <c>ExpectPublishedInAnyOrder</c> work out of process.
/// Every option returns a plugin that shares this plugin's recorder and consumer, so a test class can read the messages differently without a second consumer.
/// </remarks>
/// <example>
/// <code>
/// await using var kafka = KafkaPlugin.Consuming(async () =&gt; await app.GetConnectionStringAsync("kafka"), ["orders"])
///     .MessageTypes(typeof(OrderPlaced));
/// </code>
/// </example>
public sealed class KafkaConsumingPlugin: IDerivedPlugin, IAsyncDisposable
{
    private static readonly TimeSpan DefaultQuietPeriod = TimeSpan.FromMilliseconds(200);

    private readonly KafkaConsumption consumption;
    private readonly KafkaReading<string, string> reading;
    private readonly TimeSpan? quietFor;
    private readonly string[] groups;

    internal KafkaConsumingPlugin(KafkaConsumption consumption) : this(consumption, KafkaReading<string, string>.Default, null, [], null)
    {
    }

    private KafkaConsumingPlugin(KafkaConsumption consumption, KafkaReading<string, string> reading, TimeSpan? quietFor,
        string[] groups, object? origin)
    {
        this.consumption = consumption;
        this.reading = reading;
        this.quietFor = quietFor;
        this.groups = groups;
        Origin = origin ?? this;
    }

    /// <summary>The messages the consumer read, for <c>ExpectPublished</c>, <c>ExpectNothingPublished</c> and <c>ExpectCausation</c>.</summary>
    /// <example>
    /// <code>
    /// ExpectPublishedIn(kafka.Published, new OrderPlaced(cartId))
    /// </code>
    /// </example>
    public Recorded<KafkaMessage<string, string>> Published => consumption.Published;

    /// <inheritdoc />
    public object Origin { get; }

    /// <summary>Lists the message types. The type header's value matches a listed type's <c>FullName</c> first, then its <c>Name</c>.</summary>
    /// <example>
    /// <code>
    /// kafka.MessageTypes(typeof(OrderPlaced), typeof(ShipOrder))
    /// </code>
    /// </example>
    public KafkaConsumingPlugin MessageTypes(params Type[] types) => With(reading: reading.With(reader => reader.MessageTypes(types)));

    /// <summary>Gives the plugin's own lookup from the type header's value to a type, returning null for an unknown one.</summary>
    /// <example>
    /// <code>
    /// kafka.MessageTypes(name =&gt; Type.GetType($"Shop.Events.{name}"))
    /// </code>
    /// </example>
    public KafkaConsumingPlugin MessageTypes(Func<string, Type?> lookupType) =>
        With(reading: reading.With(reader => reader.MessageTypes(lookupType)));

    /// <summary>Sets the app's own header names.</summary>
    /// <example>
    /// <code>
    /// kafka.Headers(new MessageHeaders { MessageType = "message-type" })
    /// </code>
    /// </example>
    public KafkaConsumingPlugin Headers(MessageHeaders names) => With(reading: reading.With(reader => reader.Headers(names)));

    /// <summary>Sets the JSON options that read the message bodies. The default is <see cref="JsonSerializerOptions.Web"/>.</summary>
    /// <example>
    /// <code>
    /// kafka.Json(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })
    /// </code>
    /// </example>
    public KafkaConsumingPlugin Json(JsonSerializerOptions options) => With(reading: reading.With(reader => reader.Json(options)));

    /// <summary>Replaces the reader entirely: the function turns a recorded message into an <see cref="Observed"/>.</summary>
    /// <example>
    /// <code>
    /// kafka.Read(recorded =&gt; new Observed(Parse(recorded.Message.Value), recorded.Message.Key))
    /// </code>
    /// </example>
    public KafkaConsumingPlugin Read(Func<KafkaMessage<string, string>, Observed> read) =>
        With(reading: reading with { Custom = read });

    /// <summary>
    /// Enables idle catch-up after each step: waits until no new message arrives on the recorded topics
    /// (and every group named with <see cref="WaitingForGroups"/> has zero lag) for <paramref name="period"/>.
    /// With this catch-up, <c>ExpectNothingPublished</c> and exact <c>ExpectPublished</c> / <c>ExpectPublishedInAnyOrder</c> work on out-of-process apps.
    /// </summary>
    /// <example>
    /// <code>
    /// kafka.QuietFor(TimeSpan.FromMilliseconds(200))
    /// </code>
    /// </example>
    public KafkaConsumingPlugin QuietFor(TimeSpan period) => With(quietFor: period);

    /// <summary>
    /// Enables idle catch-up after each step and waits until each listed Kafka consumer group has committed up to the end offset of every assigned partition
    /// and the topics stay quiet (for 200 ms by default, or the period passed to <see cref="QuietFor"/>).
    /// </summary>
    /// <example>
    /// <code>
    /// kafka.WaitingForGroups("shipping", "notifications")
    /// </code>
    /// </example>
    public KafkaConsumingPlugin WaitingForGroups(params string[] consumerGroups) =>
        With(quietFor: quietFor ?? DefaultQuietPeriod, groups: [.. groups, .. consumerGroups]);

    /// <inheritdoc />
    public void Register(SpecificationPluginRegistration registration)
    {
        if (quietFor is { } period)
            registration.Recording(Published, reading.Read,
                new QuietCatchUp<KafkaMessage<string, string>>(Published, () => registration.Clock, period,
                    groups.Length == 0 ? null : context => consumption.IsQuiet(groups, context, registration.Deadline)));
        else
            registration.Recording(Published, reading.Read);
        registration.Starting(new Start(consumption, registration));
    }

    /// <summary>Stops the consumer. It is safe to call on any plugin made from this one.</summary>
    /// <example>
    /// <code>
    /// await kafka.DisposeAsync();
    /// </code>
    /// </example>
    public ValueTask DisposeAsync() => consumption.DisposeAsync();

    private KafkaConsumingPlugin With(KafkaReading<string, string>? reading = null, TimeSpan? quietFor = null,
        string[]? groups = null) =>
        new(consumption, reading ?? this.reading, quietFor ?? this.quietFor, groups ?? this.groups, Origin);

    private sealed class Start(KafkaConsumption consumption, SpecificationPluginRegistration registration): ICatchUp
    {
        public Task CatchUp(CatchUpContext context) => consumption.Start(context, registration.Deadline);
    }
}
