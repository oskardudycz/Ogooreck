using Ogooreck.API;
using Wolverine;
using Wolverine.Tracking;

namespace Ogooreck.Wolverine;

internal sealed class StepCondition(CatchUpContext context, int attempts, HandlerErrors errors, Func<Envelope, Observed> read)
    : ITrackedCondition
{
    private static readonly HashSet<MessageEventType> Done =
    [
        MessageEventType.MessageSucceeded, MessageEventType.MovedToErrorQueue, MessageEventType.Discarded,
        MessageEventType.NoHandlers, MessageEventType.NoRoutes
    ];

    private readonly Lock gate = new();
    private readonly Dictionary<Guid, Envelope> open = [];
    private readonly Dictionary<Guid, int> deliveries = [];
    private readonly Dictionary<Guid, Envelope> failing = [];
    private readonly HashSet<string> correlationIds = [];
    private bool abandoned;
    private string? firstActivityId;

    public IReadOnlyCollection<string> CorrelationIds
    {
        get
        {
            lock (gate)
                return [.. correlationIds];
        }
    }

    public string? FirstActivityId
    {
        get
        {
            lock (gate)
                return firstActivityId;
        }
    }

    public int Deliveries
    {
        get
        {
            lock (gate)
                return deliveries.Values.Sum();
        }
    }

    public int FailedMessages
    {
        get
        {
            lock (gate)
                return deliveries.Keys.Count(id => errors.Of(id) is not null);
        }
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
        lock (gate)
        {
            firstActivityId ??= record.ActivityId;
            if (envelope.CorrelationId is { } correlationId)
                correlationIds.Add(correlationId);
            if (Opens(record))
                open.TryAdd(envelope.Id, envelope);
            if (type == MessageEventType.ExecutionStarted)
            {
                deliveries[envelope.Id] = deliveries.GetValueOrDefault(envelope.Id) + 1;
                if (deliveries[envelope.Id] == attempts + 1)
                    failing[envelope.Id] = envelope;
            }

            if (Done.Contains(type))
                open.Remove(envelope.Id);
        }

        if (type == MessageEventType.MovedToErrorQueue)
            context.Skipped(ConsumerOf(envelope), read(envelope), record.Exception);
        ReportFailure(envelope.Id);
    }

    public bool IsCompleted()
    {
        lock (gate)
            return abandoned || open.Count + failing.Count == 0;
    }

    public void ReportFailure(Guid id)
    {
        Envelope? envelope;
        string error;
        lock (gate)
        {
            if (!failing.TryGetValue(id, out envelope) || errors.Of(id) is not { } found)
                return;
            error = found;
            failing.Remove(id);
            open.Remove(id);
        }

        context.Failed(ConsumerOf(envelope), read(envelope), new InvalidOperationException(error));
    }

    private static bool Opens(EnvelopeRecord record) =>
        record.MessageEventType switch
        {
            MessageEventType.Sent => record.Envelope!.Status != EnvelopeStatus.Scheduled && record.Envelope.Destination!.Scheme == "local",
            MessageEventType.Received or MessageEventType.ExecutionStarted or MessageEventType.Requeued => true,
            _ => false
        };

    private static string ConsumerOf(Envelope envelope) => $"Wolverine handler of {envelope.Message!.GetType().Name}";
}
