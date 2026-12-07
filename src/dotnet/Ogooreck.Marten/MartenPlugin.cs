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
/// It returns at once when the app has no async projections, or no daemon runs them. A projection that fails with Marten's skipping off fails the step at once, and so does a subscription that reports a critical failure:
/// with the event when Marten names one, and without it when Marten blames no event, as for a subscription that can't reach its broker. A subscription names its event by reporting <c>new ApplyEventException(@event, error)</c>.
/// An event Marten skips is listed on the step's <c>catch-up</c> span. When the deadline passes first, the step fails with how far each projection got.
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
    private readonly ShardSelection waiting;

    /// <summary>Creates a plugin that records the appended events and waits for the projections.</summary>
    /// <example>
    /// <code>
    /// public static readonly MartenPlugin Marten = new();
    /// </code>
    /// </example>
    public MartenPlugin() : this(new Recorded<IEvent>(), new ShardSelection([], [], []), null) { }

    private MartenPlugin(Recorded<IEvent> appended, ShardSelection waiting, object? origin)
    {
        Appended = appended;
        this.waiting = waiting;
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
    public MartenPlugin WaitingOnlyFor<TView>() => new(Appended, waiting with { Views = [.. waiting.Views, typeof(TView)] }, Origin);

    /// <summary>
    /// Returns a plugin that shares <see cref="Appended"/> and waits only for the async projections and subscriptions you name, such as <c>CartView</c> or <c>KafkaProducer</c> for the shard <c>KafkaProducer:All</c>.
    /// A subscription builds no view, so name it here to wait for it. Calling it again, or with <see cref="WaitingOnlyFor{TView}"/>, adds to the list.
    /// The first step fails when a name matches no projection or subscription of the app.
    /// </summary>
    /// <example>
    /// <code>
    /// Events.Marten.WaitingOnlyFor("CustomerIncidentsSummary", "KafkaProducer")
    /// </code>
    /// </example>
    public MartenPlugin WaitingOnlyFor(params string[] names) => new(Appended, waiting with { Names = [.. waiting.Names, .. names] }, Origin);

    /// <summary>
    /// Returns a plugin that shares <see cref="Appended"/> and doesn't wait for the async projections and subscriptions you name, for example a subscription that forwards events to a broker the tests don't read.
    /// It waits for all the others, including those added later. The first step fails when a name matches no projection or subscription of the app.
    /// </summary>
    /// <example>
    /// <code>
    /// Events.Marten.NotWaitingFor("KafkaProducer", "SignalRProducer")
    /// </code>
    /// </example>
    public MartenPlugin NotWaitingFor(params string[] names) => new(Appended, waiting with { Excluded = [.. waiting.Excluded, .. names] }, Origin);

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
        registration.Appending(Appended, Read, new ProjectionsCatchUp(registration, Origin, waiting, Read));
        if (waiting.Names.Length > 0 || waiting.Excluded.Length > 0)
            registration.Starting(_ => CheckNames(registration));
    }

    private Task CheckNames(SpecificationPluginRegistration registration)
    {
        var options = (StoreOptions)registration.AppServices.GetRequiredService<IDocumentStore>().Options;
        var names = options.Projections.AllShards().Select(shard => shard.Name.Name).Distinct().Order().ToArray();
        string? Missing(string method, string[] named) =>
            named.Where(name => !names.Contains(name)).ToArray() is { Length: > 0 } missing
                ? $"Marten plugin: {method} names {string.Join(", ", missing)}, but the app's projections and subscriptions are: {string.Join(", ", names)}."
                : null;
        return (Missing("WaitingOnlyFor", waiting.Names) ?? Missing("NotWaitingFor", waiting.Excluded)) is { } error
            ? throw new InvalidOperationException(error)
            : Task.CompletedTask;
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
