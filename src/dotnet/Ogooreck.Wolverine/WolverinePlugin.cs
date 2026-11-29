using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ogooreck.API;
using Wolverine;

namespace Ogooreck.Wolverine;

/// <summary>
/// Plugins Wolverine into a specification: it records each envelope the app publishes, catches up by wrapping each step in Wolverine's tracked session,
/// and sets the publish function so <c>Publish</c> steps go through the <see cref="IMessagePublisher"/> in the app's services: its own one, which publishes on <see cref="IMessageBus"/>,
/// unless the app or the test registers another. It works in-process only.
/// </summary>
/// <remarks>
/// It records what the tracked session saw sent, so only messages published while a step runs count. Wolverine's own messages and the app's commands are recorded too;
/// use <see cref="MessageTypes(Type[])"/> to keep only your messages. A test project usually holds one plugin in a static field.
/// Wolverine's tracked sessions don't run in parallel, so keep the tests that use the plugin in one serial collection.
/// The session ends when every message the step caused is done, or when Ogooreck's deadline passes. Messages that earlier steps caused and that keep running don't hold it.
/// A message Wolverine moves to its dead letter queue is a skip; a message delivered more than <see cref="ConsumerFailsAfter"/> times fails the step at once.
/// </remarks>
/// <example>
/// <code>
/// public static class Messaging
/// {
///     public static readonly WolverinePlugin Wolverine = new();
/// }
///
/// public class ShopApi(): ApiSpecification&lt;Program&gt;(spec =&gt; spec.Use(Messaging.Wolverine));
///
/// ExpectPublishedIn(Messaging.Wolverine.Published, new OrderPlaced(cartId))
/// </code>
/// </example>
public sealed class WolverinePlugin: IDerivedPlugin
{
    private const int DefaultAttempts = 3;

    private readonly Func<Type, bool> include;
    private readonly int attempts;

    /// <summary>Creates a plugin that records every message the app publishes. Use <see cref="MessageTypes(Type[])"/> to keep Wolverine's own messages out.</summary>
    /// <example>
    /// <code>
    /// public static readonly WolverinePlugin Wolverine = new();
    /// </code>
    /// </example>
    public WolverinePlugin() : this(new Recorded<Envelope>(), _ => true, DefaultAttempts, null) { }

    private WolverinePlugin(Recorded<Envelope> published, Func<Type, bool> include, int attempts, object? origin)
    {
        Published = published;
        this.include = include;
        this.attempts = attempts;
        Origin = origin ?? this;
    }

    /// <summary>The envelopes the app published, for <c>ExpectPublished</c>, <c>ExpectNothingPublished</c> and <c>ExpectCausation</c>.</summary>
    /// <example>
    /// <code>
    /// ExpectPublishedIn(Messaging.Wolverine.Published, new OrderPlaced(cartId))
    /// </code>
    /// </example>
    public Recorded<Envelope> Published { get; }

    /// <inheritdoc />
    public object Origin { get; }

    /// <summary>Returns a plugin that shares <see cref="Published"/> and records only messages of the given types, or of types derived from them.</summary>
    /// <example>
    /// <code>
    /// Messaging.Wolverine.MessageTypes(typeof(OrderPlaced), typeof(ShipOrder))
    /// </code>
    /// </example>
    public WolverinePlugin MessageTypes(params Type[] types) =>
        MessageTypes(type => types.Any(listed => listed.IsAssignableFrom(type)));

    /// <summary>Returns a plugin that shares <see cref="Published"/> and records only messages whose type the function accepts.</summary>
    /// <example>
    /// <code>
    /// Messaging.Wolverine.MessageTypes(type =&gt; type.Namespace == typeof(OrderPlaced).Namespace)
    /// </code>
    /// </example>
    public WolverinePlugin MessageTypes(Func<Type, bool> accept) => new(Published, accept, attempts, Origin);

    /// <summary>
    /// Returns a plugin that shares <see cref="Published"/> and counts a handler as failed on a message when Wolverine delivers that message <paramref name="attempts"/> + 1 times,
    /// for error policies that requeue or retry for ever. The step then fails at once with the handler's last exception. The default is 3 attempts.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.Wolverine.ConsumerFailsAfter(attempts: 5)
    /// </code>
    /// </example>
    public WolverinePlugin ConsumerFailsAfter(int attempts) => new(Published, include, attempts, Origin);

    /// <summary>Checks that Wolverine moved <paramref name="message"/> to its dead letter queue after the When step, because its handler failed on it.</summary>
    /// <example>
    /// <code>
    /// Messaging.Wolverine.ExpectDeadLettered(new ShipOrder(cartId))
    /// </code>
    /// </example>
    public Expectation ExpectDeadLettered(object message) =>
        ApiSpecification.ExpectConsumerSkip(message, ConsumerOf(message));

    /// <summary>
    /// Checks that the handler of <paramref name="message"/> failed on it after the When step: Wolverine delivered it more than <see cref="ConsumerFailsAfter"/> times.
    /// The When step then accepts that failure instead of failing at once.
    /// </summary>
    /// <example>
    /// <code>
    /// Messaging.Wolverine.ExpectHandlerFailure(new ShipOrder(cartId))
    /// </code>
    /// </example>
    public Expectation ExpectHandlerFailure(object message) =>
        ApiSpecification.ExpectConsumerFailure(message, ConsumerOf(message));

    /// <summary>Checks that a handler failed on <paramref name="message"/> after the When step, as <c>ApiSpecification.ExpectConsumerFailure</c> does.</summary>
    /// <example>
    /// <code>
    /// Messaging.Wolverine.ExpectConsumerFailure(new ShipOrder(cartId))
    /// </code>
    /// </example>
    public Expectation ExpectConsumerFailure(object message) => ApiSpecification.ExpectConsumerFailure(message);

    /// <summary>Checks that Wolverine skipped <paramref name="message"/> after the When step, as <c>ApiSpecification.ExpectConsumerSkip</c> does.</summary>
    /// <example>
    /// <code>
    /// Messaging.Wolverine.ExpectConsumerSkip(new ShipOrder(cartId))
    /// </code>
    /// </example>
    public Expectation ExpectConsumerSkip(object message) => ApiSpecification.ExpectConsumerSkip(message);

    /// <inheritdoc />
    public void Register(SpecificationPluginRegistration registration) =>
        registration
            .Services(services => services.TryAddScoped<IMessagePublisher, WolverinePublisher>())
            .Recording(Published, Read, new SessionTracker(registration, include, Published, attempts, Read))
            .Publishing((request, ct) => Publish(registration, request, ct));

    private static string ConsumerOf(object message) => $"Wolverine handler of {message.GetType().Name}";

    private static async Task Publish(SpecificationPluginRegistration registration, PublishRequest request,
        CancellationToken ct)
    {
        await using var scope = registration.AppServices.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessagePublisher>().Publish(request, ct);
    }

    private static Observed Read(Envelope envelope) =>
        new(envelope.Message!, envelope.ParentId, envelope.Id.ToString(), envelope.CorrelationId,
            envelope.ConversationId == Guid.Empty ? null : envelope.ConversationId.ToString());
}
