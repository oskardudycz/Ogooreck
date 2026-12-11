using Microsoft.Extensions.Time.Testing;

namespace Ogooreck.Testing;

public sealed class TestClock: FakeTimeProvider
{
    private int createdTimers;
    private TaskCompletionSource timerCreated = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TestClock()
        : base(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
    {
    }

    public int CreatedTimers => Volatile.Read(ref createdTimers);

    public Task NextTimer => Volatile.Read(ref timerCreated).Task;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        if (dueTime != Timeout.InfiniteTimeSpan)
        {
            Interlocked.Increment(ref createdTimers);
            Interlocked.Exchange(ref timerCreated, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))
                .TrySetResult();
        }
        return timer;
    }
}
