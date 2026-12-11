namespace Ogooreck.API;

/// <summary>
/// A catch-up for out-of-process apps: waits until <paramref name="isQuiet"/> reports that the broker has no pending work
/// and <paramref name="recorded"/> receives no new items for <paramref name="quietFor"/>, measured on <paramref name="clock"/>.
/// </summary>
/// <example>
/// <code>
/// registration.Recording(Published, Read, new QuietCatchUp&lt;Message&gt;(Published, () =&gt; registration.Clock, TimeSpan.FromMilliseconds(200), CheckBroker))
/// </code>
/// </example>
public sealed class QuietCatchUp<T>(Recorded<T> recorded, Func<TimeProvider> clock, TimeSpan quietFor,
    Func<CatchUpContext, Task<bool>>? isQuiet = null): ICatchUp
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);

    /// <inheritdoc />
    public async Task CatchUp(CatchUpContext context)
    {
        var currentClock = clock();
        var check = isQuiet ?? (_ => Task.FromResult(true));
        var poll = quietFor < PollInterval ? quietFor : PollInterval;

        while (true)
        {
            var before = recorded.Count();
            var next = recorded.Next;
            if (!await check(context))
            {
                await Wait(next, poll, currentClock, context.Token);
                continue;
            }

            await Wait(next, quietFor, currentClock, context.Token);
            if (recorded.Count() == before && await check(context))
                return;
        }
    }

    private static async Task Wait(Task next, TimeSpan duration, TimeProvider clock, CancellationToken ct)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delay = Task.Delay(duration, clock, timer.Token);
        var first = await Task.WhenAny(next, delay);
        await timer.CancelAsync();
        if (first == delay)
            ct.ThrowIfCancellationRequested();
    }
}
