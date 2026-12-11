using System.Diagnostics;

namespace Ogooreck.API;

/// <summary>
/// The order in which an app called the services that <see cref="CallRecorder"/> wraps.
/// Services wrapped with the same <see cref="CallOrder"/> record their completed calls in the order the app made them, even when a later call completes first.
/// </summary>
/// <example>
/// <code>
/// var order = new CallOrder();
/// var channel = CallRecorder.Wrap(inner, nameof(IChannel.BasicPublishAsync), Record, order);
/// </code>
/// </example>
public sealed class CallOrder
{
    private readonly Lock gate = new();
    private readonly Dictionary<ActivityTraceId, Queue<Call>> calls = [];
    private readonly Func<object?[], string?> traceparentOf;

    /// <summary>Creates a call order in which a completed call waits for every earlier call.</summary>
    /// <example>
    /// <code>
    /// var order = new CallOrder();
    /// </code>
    /// </example>
    public CallOrder() : this(_ => null) { }

    /// <summary>
    /// Creates a call order in which a completed call waits only for the earlier calls of the same trace, so the messages of one test step never wait for another step's, also when tests run in parallel against one app.
    /// <paramref name="traceparentOf"/> reads the W3C <c>traceparent</c> from a call's arguments, usually from the message's headers, the same one recording uses to tell which step sent the message. Calls without one wait for each other.
    /// </summary>
    /// <example>
    /// <code>
    /// var order = new CallOrder(arguments =&gt; HeaderOf((IReadOnlyBasicProperties)arguments[3]!, "traceparent"));
    /// </code>
    /// </example>
    public CallOrder(Func<object?[], string?> traceparentOf) => this.traceparentOf = traceparentOf;

    internal Call Called(Action<object?[]> record, object?[] arguments, Func<object?[], string?>? traceparent = null)
    {
        var traceId = ActivityContext.TryParse((traceparent ?? traceparentOf)(arguments), null, out var context) ? context.TraceId : default;
        var call = new Call(record, traceId);
        lock (gate)
        {
            if (!calls.TryGetValue(traceId, out var queue))
                calls[traceId] = queue = new Queue<Call>();
            queue.Enqueue(call);
        }
        return call;
    }

    internal void Succeeded(Call call, object?[] arguments) => Finished(call, arguments);

    internal void Failed(Call call) => Finished(call, null);

    private void Finished(Call call, object?[]? arguments)
    {
        lock (gate)
        {
            call.Finished = true;
            call.Arguments = arguments;
            var queue = calls[call.TraceId];
            while (queue.TryPeek(out var first) && first.Finished)
            {
                queue.Dequeue();
                if (first.Arguments is { } recorded)
                    first.Record(recorded);
            }
            if (queue.Count == 0)
                calls.Remove(call.TraceId);
        }
    }

    internal sealed class Call(Action<object?[]> record, ActivityTraceId traceId)
    {
        public Action<object?[]> Record { get; } = record;

        public ActivityTraceId TraceId { get; } = traceId;

        public bool Finished { get; set; }

        public object?[]? Arguments { get; set; }
    }
}
