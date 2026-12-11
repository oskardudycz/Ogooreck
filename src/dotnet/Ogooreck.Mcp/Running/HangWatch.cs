namespace Ogooreck.Mcp;

internal sealed class HangWatch(SpanReceiver receiver, CollectedSpans collected, TimeProvider clock)
{
    public async Task<bool> StopWhenSilent(Action stop, Task exited, TimeSpan limit, CancellationToken ct)
    {
        DateTimeOffset? stopAt = null;
        var seenProgress = 0;
        while (true)
        {
            var received = receiver.Received;
            var remaining = stopAt is { } at
                ? TimeSpan.FromTicks(Math.Max(0, (at - clock.GetUtcNow()).Ticks))
                : Timeout.InfiniteTimeSpan;
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var silent = Task.Delay(remaining, clock, timer.Token);
            var first = await Task.WhenAny(exited, received, silent);
            await timer.CancelAsync();
            if (first == exited)
                return false;
            if (first == silent)
            {
                ct.ThrowIfCancellationRequested();
                stop();
                return true;
            }

            var all = collected.All();
            var progress = all.Count(span => !IsWaitState(span));
            if (stopAt is null ? all.Any(span => span.Scope == "Ogooreck") : progress > seenProgress)
                stopAt = clock.GetUtcNow() + limit;
            seenProgress = progress;
        }
    }

    private static bool IsWaitState(CollectedSpan span) =>
        span.Scope == "Ogooreck" && span.Attributes.ContainsKey("ogooreck.wait.progress");
}
