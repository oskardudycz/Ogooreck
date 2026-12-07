using System.Collections.Concurrent;
using System.Diagnostics;
using Ogooreck.API;
using Wolverine;
using Wolverine.Tracking;

namespace Ogooreck.Wolverine;

internal sealed class SessionTracker(SpecificationPluginRegistration registration, Func<Type, bool> include,
    Recorded<Envelope> published, int attempts, Func<Envelope, Observed> read): IStepTracker
{
    private const int EntriesKeptAtEachEnd = 60;

    private readonly SemaphoreSlim oneSessionAtATime = new(1, 1);
    private readonly ConcurrentDictionary<string, byte> earlierSteps = new();

    public async Task Track(Func<CancellationToken, Task> step, CatchUpContext context)
    {
        await oneSessionAtATime.WaitAsync(context.Token);
        var started = DateTimeOffset.UtcNow;
        var condition = new StepCondition(context, attempts, read);
        string? ended = null;
        try
        {
            await using var abandoning = context.Token.Register(condition.Abandon);
            var tracking = registration.AppServices
                .TrackActivity(Timeout.InfiniteTimeSpan)
                .DoNotAssertOnExceptionsDetected()
                .DoNotAssertOnTimeout()
                .IgnoreEnvelopes(envelope => envelope.CorrelationId is { } id && earlierSteps.ContainsKey(id))
                .WaitForCondition(condition);
            var session = await tracking.ExecuteAndWaitAsync((Func<IMessageContext, Task>)(async _ =>
            {
                await step(context.Token);
                tracking.Timeout(context.TimeLeft);
            }));
            ended = $"{session.Status}";

            foreach (var envelope in session.Sent.Envelopes().Where(sent => include(sent.Message!.GetType())))
                published.Add(envelope);
        }
        finally
        {
            var seen = condition.Seen();
            Trace(started, seen, ended);
            foreach (var correlationId in seen.CorrelationIds)
                earlierSteps.TryAdd(correlationId, 0);
            oneSessionAtATime.Release();
        }

        if (!condition.IsCompleted())
            await Task.Delay(Timeout.Infinite, context.Token);
    }

    private static void Trace(DateTimeOffset started, StepCondition.Snapshot seen, string? ended)
    {
        using var waited = WolverineTracing.Source.StartActivity("Wolverine wait for the handlers", ActivityKind.Internal, seen.FirstActivityId,
            [new("ogooreck.wolverine.deliveries", seen.Deliveries), new("ogooreck.wolverine.failed_messages", seen.FailedMessages),
                new("ogooreck.wolverine.open_messages", seen.OpenMessages), new("ogooreck.wolverine.session_status", ended),
                new("ogooreck.wolverine.stopped_waiting", seen.StoppedWaiting)],
            startTime: started)!;
        var history = seen.History;
        var dropped = history.Length - 2 * EntriesKeptAtEachEnd;
        var kept = dropped > 0
            ? [.. history[..EntriesKeptAtEachEnd], Dropped(dropped, history[EntriesKeptAtEachEnd].Timestamp), .. history[^EntriesKeptAtEachEnd..]]
            : history;
        foreach (var entry in kept)
            waited.AddEvent(entry);
    }

    private static ActivityEvent Dropped(int entries, DateTimeOffset from) =>
        new("entries dropped", from, new ActivityTagsCollection { ["ogooreck.wolverine.dropped_entries"] = entries });
}
