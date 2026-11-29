using System.Collections.Concurrent;
using System.Diagnostics;
using Ogooreck.API;
using Wolverine;
using Wolverine.Tracking;

namespace Ogooreck.Wolverine;

internal sealed class SessionTracker(SpecificationPluginRegistration registration, Func<Type, bool> include,
    Recorded<Envelope> published, int attempts, Func<Envelope, Observed> read): IStepTracker
{
    private readonly SemaphoreSlim oneSessionAtATime = new(1, 1);
    private readonly ConcurrentDictionary<string, byte> earlierSteps = new();
    private readonly HandlerErrors errors = HandlerErrors.Shared;

    public async Task Track(Func<CancellationToken, Task> step, CatchUpContext context)
    {
        await oneSessionAtATime.WaitAsync(context.Token);
        var started = DateTimeOffset.UtcNow;
        var condition = new StepCondition(context, attempts, errors, read);
        errors.Watch(condition);
        try
        {
            await using var abandoning = context.Token.Register(condition.Abandon);
            var session = await registration.AppServices
                .TrackActivity(context.TimeLeft)
                .DoNotAssertOnExceptionsDetected()
                .DoNotAssertOnTimeout()
                .IgnoreEnvelopes(envelope => envelope.CorrelationId is { } id && earlierSteps.ContainsKey(id))
                .WaitForCondition(condition)
                .ExecuteAndWaitAsync((Func<IMessageContext, Task>)(_ => step(context.Token)));

            foreach (var envelope in session.Sent.Envelopes().Where(sent => include(sent.Message!.GetType())))
                published.Add(envelope);
        }
        finally
        {
            errors.Unwatch(condition);
            using var waited = WolverineTracing.Source.StartActivity("Wolverine wait for the handlers", ActivityKind.Internal, condition.FirstActivityId,
                [new("ogooreck.wolverine.deliveries", condition.Deliveries), new("ogooreck.wolverine.failed_messages", condition.FailedMessages)],
                startTime: started);
            foreach (var correlationId in condition.CorrelationIds)
                earlierSteps.TryAdd(correlationId, 0);
            oneSessionAtATime.Release();
        }
    }
}
