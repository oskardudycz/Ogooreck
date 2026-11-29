using JasperFx.Events;
using JasperFx.Events.Daemon;
using Marten;
using Marten.Events;
using Marten.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ogooreck.API;

namespace Ogooreck.Marten;

/// <summary>
/// Plugins Marten into a specification: it records each event the app appends, configures <c>AppendToStream(...)</c> steps and catches up by waiting for the async projections.
/// It registers a session listener in the test host, so it works in-process only.
/// </summary>
/// <remarks>
/// The catch-up waits, without polling, until each async projection the daemon runs has processed the highest event the app appended, woken by Marten's shard state tracker.
/// It returns at once when the app has no async projections, or no daemon runs them. A projection that fails with Marten's skipping off fails the step at once;
/// an event Marten skips is listed on the step's <c>catch-up</c> span. When the deadline passes first, the step fails with how far each projection got.
/// It turns on <c>UseListenNotifyForEventAppends</c> in the test host, so the async daemon picks up an append at once instead of at its next poll.
/// </remarks>
/// <example>
/// <code>
/// public static class Events
/// {
///     public static readonly MartenPlugin Marten = new();
/// }
///
/// public class ShopApi(): ApiSpecification&lt;Program&gt;(spec =&gt; spec.Use(Events.Marten));
///
/// ExpectAppendedIn(Events.Marten.Appended, new OrderPlaced(cartId))
/// </code>
/// </example>
public sealed class MartenPlugin: IDerivedPlugin
{
    private readonly Type[] waitingOnlyFor;

    /// <summary>Creates a plugin that records the appended events and waits for the projections.</summary>
    /// <example>
    /// <code>
    /// public static readonly MartenPlugin Marten = new();
    /// </code>
    /// </example>
    public MartenPlugin() : this(new Recorded<IEvent>(), [], null) { }

    private MartenPlugin(Recorded<IEvent> appended, Type[] waitingOnlyFor, object? origin)
    {
        Appended = appended;
        this.waitingOnlyFor = waitingOnlyFor;
        Origin = origin ?? this;
    }

    /// <summary>The events the app appended, for <c>ExpectAppended</c>, <c>ExpectNothingAppended</c> and <c>ExpectCausation</c>.</summary>
    /// <example>
    /// <code>
    /// ExpectAppendedIn(Events.Marten.Appended, new OrderPlaced(cartId))
    /// </code>
    /// </example>
    public Recorded<IEvent> Appended { get; }

    /// <inheritdoc />
    public object Origin { get; }

    /// <summary>
    /// Returns a plugin that shares <see cref="Appended"/> and waits only for the async projections that publish <typeparamref name="TView"/>, so a test doesn't wait for projections it doesn't read.
    /// Calling it again adds another view.
    /// </summary>
    /// <example>
    /// <code>
    /// Events.Marten.WaitingOnlyFor&lt;CartView&gt;()
    /// </code>
    /// </example>
    public MartenPlugin WaitingOnlyFor<TView>() => new(Appended, [.. waitingOnlyFor, typeof(TView)], Origin);

    /// <summary>
    /// Checks that the async projection of <typeparamref name="TView"/> failed on <paramref name="event"/> after the When step, with Marten's skipping turned off, so Marten stopped it.
    /// The When step then accepts that failure instead of failing at once.
    /// </summary>
    /// <example>
    /// <code>
    /// Events.Marten.ExpectProjectionFailure&lt;OrderStatus&gt;(new OrderPlaced(cartId))
    /// </code>
    /// </example>
    public Expectation ExpectProjectionFailure<TView>(object @event) =>
        ApiSpecification.ExpectConsumerFailure(@event, ConsumerOf<TView>());

    /// <summary>Checks that the async projection of <typeparamref name="TView"/> failed on <paramref name="event"/> after the When step and Marten skipped the event, as it does by default.</summary>
    /// <example>
    /// <code>
    /// Events.Marten.ExpectProjectionSkipped&lt;OrderStatus&gt;(new OrderPlaced(cartId))
    /// </code>
    /// </example>
    public Expectation ExpectProjectionSkipped<TView>(object @event) =>
        ApiSpecification.ExpectConsumerSkip(@event, ConsumerOf<TView>());

    /// <summary>Checks that an async projection failed on <paramref name="event"/> after the When step, as <c>ApiSpecification.ExpectConsumerFailure</c> does.</summary>
    /// <example>
    /// <code>
    /// Events.Marten.ExpectConsumerFailure(new OrderPlaced(cartId))
    /// </code>
    /// </example>
    public Expectation ExpectConsumerFailure(object @event) => ApiSpecification.ExpectConsumerFailure(@event);

    /// <summary>Checks that Marten skipped <paramref name="event"/> in an async projection after the When step, as <c>ApiSpecification.ExpectConsumerSkip</c> does.</summary>
    /// <example>
    /// <code>
    /// Events.Marten.ExpectConsumerSkip(new OrderPlaced(cartId))
    /// </code>
    /// </example>
    public Expectation ExpectConsumerSkip(object @event) => ApiSpecification.ExpectConsumerSkip(@event);

    /// <inheritdoc />
    public void Register(SpecificationPluginRegistration registration)
    {
        registration.Services(AddListener);
        registration.AppendingToStream((request, ct) => AppendToStream(registration, request, ct));
        registration.Appending(Appended, Read, new ProjectionsCatchUp(registration, Origin, waitingOnlyFor, Read));
    }

    private static string ConsumerOf<TView>() => $"Marten projection {typeof(TView).Name}:All";

    private static async Task AppendToStream(SpecificationPluginRegistration registration, AppendToStreamRequest request,
        CancellationToken ct)
    {
        await using var scope = registration.AppServices.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IStreamAppender>().AppendToStream(request, ct);
    }

    private void AddListener(IServiceCollection services)
    {
        var state = new MartenState();
        services.AddKeyedSingleton(Origin, state);
        services.TryAddScoped<IStreamAppender, MartenStreamAppender>();
        services.ConfigureMarten(options =>
        {
            options.Listeners.Add(new AppendedEventsListener(Appended, state));
            options.Events.UseListenNotifyForEventAppends = true;
        });
    }

    private static Observed Read(IEvent appended) =>
        new(appended.Data, appended.GetHeader("traceparent")?.ToString(), appended.Id.ToString(),
            appended.CorrelationId, appended.CausationId);

    private sealed class AppendedEventsListener(Recorded<IEvent> appended, MartenState state): DocumentSessionListenerBase
    {
        public override Task AfterCommitAsync(IDocumentSession session, IChangeSet commit, CancellationToken token)
        {
            foreach (var @event in commit.GetEvents())
            {
                state.Appended(@event);
                appended.Add(@event);
            }

            foreach (var deadLetter in commit.Inserted.Concat(commit.Updated).OfType<DeadLetterEvent>())
                state.DeadLettered(deadLetter);
            return Task.CompletedTask;
        }
    }
}
