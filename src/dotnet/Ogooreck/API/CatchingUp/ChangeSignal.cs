namespace Ogooreck.API;

/// <summary>
/// A reusable signal for catch-ups and recorders that wait for state changes without polling.
/// Capture <see cref="Next"/> before checking the state, then await it with a cancellation token if the state is not ready yet.
/// </summary>
/// <example>
/// <code>
/// var next = signal.Next;
/// if (!IsReady())
///     await next.WaitAsync(context.Token);
/// </code>
/// </example>
public sealed class ChangeSignal
{
    private readonly Lock gate = new();
    private TaskCompletionSource next = New();

    /// <summary>A task that completes when <see cref="Notify"/> or <see cref="Fail"/> is called next.</summary>
    /// <example>
    /// <code>
    /// var next = signal.Next;
    /// await next.WaitAsync(ct);
    /// </code>
    /// </example>
    public Task Next
    {
        get
        {
            lock (gate)
                return next.Task;
        }
    }

    /// <summary>Wakes every current waiter and arms the signal for the next wait.</summary>
    /// <example>
    /// <code>
    /// signal.Notify();
    /// </code>
    /// </example>
    public void Notify() => Swap().SetResult();

    /// <summary>Fails every current waiter with <paramref name="error"/> and arms the signal for the next wait.</summary>
    /// <example>
    /// <code>
    /// signal.Fail(new InvalidOperationException("The tracker stopped."));
    /// </code>
    /// </example>
    public void Fail(Exception error) => Swap().SetException(error);

    private TaskCompletionSource Swap()
    {
        lock (gate)
        {
            var current = next;
            next = New();
            return current;
        }
    }

    private static TaskCompletionSource New() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
