using System.Diagnostics;
using Ogooreck.API;
using Wolverine;
using Wolverine.Tracking;

namespace Ogooreck.Wolverine;

internal sealed class StepCondition(CatchUpContext context, int attempts, Func<Envelope, Observed> read): ITrackedCondition
{
    private static readonly HashSet<MessageEventType> Done =
    [
        MessageEventType.MessageSucceeded, MessageEventType.MovedToErrorQueue, MessageEventType.Discarded,
        MessageEventType.NoHandlers, MessageEventType.NoRoutes
    ];

    private readonly Lock gate = new();
    private readonly Dictionary<Guid, Envelope> open = [];
    private readonly Dictionary<Guid, int> deliveries = [];
    private readonly Dictionary<Guid, string> handlerErrors = [];
    private readonly HashSet<string> correlationIds = [];
    private readonly HashSet<Guid> failed = [];
    private readonly List<ActivityEvent> history = [];
    private bool abandoned;
    private string? firstActivityId;

    public Snapshot Seen()
    {
        lock (gate)
            return new Snapshot(firstActivityId, [.. correlationIds], deliveries.Values.Sum(), handlerErrors.Count, open.Count, abandoned, [.. history]);
    }

    public void Abandon()
    {
        lock (gate)
            abandoned = true;
    }

    public void Record(EnvelopeRecord record)
    {
        var envelope = record.Envelope!;
        var type = record.MessageEventType;
        string? failure = null;
        lock (gate)
        {
            firstActivityId ??= record.ActivityId;
            history.Add(Entry($"{type}", envelope));
            if (envelope.CorrelationId is { } correlationId)
                correlationIds.Add(correlationId);
            if (Opens(record) && !failed.Contains(envelope.Id))
                open.TryAdd(envelope.Id, envelope);
            if (type == MessageEventType.Requeued)
                handlerErrors[envelope.Id] = ErrorOf(Activity.Current!);
            if (type == MessageEventType.ExecutionStarted)
            {
                deliveries[envelope.Id] = deliveries.GetValueOrDefault(envelope.Id) + 1;
                if (deliveries[envelope.Id] == attempts + 1)
                {
                    failure = handlerErrors.GetValueOrDefault(envelope.Id, "");
                    failed.Add(envelope.Id);
                }
            }

            if (Done.Contains(type))
                open.Remove(envelope.Id);
            Report(ConsumerOf(envelope));
        }

        if (type == MessageEventType.MovedToErrorQueue)
            context.Skipped(ConsumerOf(envelope), read(envelope), record.Exception);
        if (failure is not null)
            Fail(envelope, failure);
    }

    public bool IsCompleted()
    {
        lock (gate)
            return abandoned || open.Count == 0;
    }

    private void Fail(Envelope envelope, string error)
    {
        context.Failed(ConsumerOf(envelope), read(envelope), new InvalidOperationException(error));
        lock (gate)
        {
            history.Add(Entry("failure reported", envelope));
            open.Remove(envelope.Id);
            Report(ConsumerOf(envelope));
        }
    }

    private void Report(string consumer)
    {
        var left = open.Values.Count(waiting => ConsumerOf(waiting) == consumer);
        if (left == 0)
            context.CaughtUp(consumer);
        else
            context.NotCaughtUp(consumer, $"not caught up. Open messages: {left}");
    }

    private static ActivityEvent Entry(string name, Envelope envelope) =>
        new(name, DateTimeOffset.UtcNow, new ActivityTagsCollection
        {
            ["ogooreck.wolverine.message_type"] = envelope.Message!.GetType().Name,
            ["ogooreck.wolverine.message_id"] = $"{envelope.Id}"
        });

    private static string ErrorOf(Activity delivery) =>
        $"{delivery.Events.LastOrDefault(item => item.Name == "exception").Tags.FirstOrDefault(tag => tag.Key == "exception.message").Value}";

    private static bool Opens(EnvelopeRecord record) =>
        record.MessageEventType switch
        {
            MessageEventType.Sent => record.Envelope!.Status != EnvelopeStatus.Scheduled && record.Envelope.Destination!.Scheme == "local",
            MessageEventType.Received or MessageEventType.ExecutionStarted or MessageEventType.Requeued => true,
            _ => false
        };

    private static string ConsumerOf(Envelope envelope) => $"Wolverine handler of {envelope.Message!.GetType().Name}";

    internal sealed record Snapshot(string? FirstActivityId, string[] CorrelationIds, int Deliveries, int FailedMessages, int OpenMessages, bool StoppedWaiting,
        ActivityEvent[] History);
}
