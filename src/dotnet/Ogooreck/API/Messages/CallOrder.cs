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
    private readonly Queue<Call> calls = new();

    internal Call Called(Action<object?[]> record)
    {
        var call = new Call(record);
        lock (gate)
            calls.Enqueue(call);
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
            while (calls.TryPeek(out var first) && first.Finished)
            {
                calls.Dequeue();
                if (first.Arguments is { } recorded)
                    first.Record(recorded);
            }
        }
    }

    internal sealed class Call(Action<object?[]> record)
    {
        public Action<object?[]> Record { get; } = record;

        public bool Finished { get; set; }

        public object?[]? Arguments { get; set; }
    }
}
