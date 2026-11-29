using Ogooreck.Assertions;

namespace Ogooreck.API;

internal static class Waiting
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(10);

    public static async Task Until(Outcome outcome, string call, Func<Task> arrival, Func<CancellationToken, Task<string?>> mismatch,
        Func<string, string> atDeadline)
    {
        var started = outcome.Clock.GetTimestamp();
        try
        {
            while (true)
            {
                var arrived = arrival();
                var found = await mismatch(outcome.CancellationToken);
                if (found is null)
                    return;
                outcome.CancellationToken.ThrowIfCancellationRequested();
                var remaining = outcome.Deadline - outcome.Clock.GetElapsedTime(started);
                if (remaining <= TimeSpan.Zero)
                    throw new AssertionException(atDeadline(found));
                using var waking = CancellationTokenSource.CreateLinkedTokenSource(outcome.CancellationToken);
                await Task.WhenAny(arrived, Task.Delay(remaining, outcome.Clock, waking.Token));
                await waking.CancelAsync();
                outcome.CancellationToken.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException exception) when (outcome.CancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(
                $"Then was cancelled while {call} was waiting, after the {outcome.When}.", exception,
                outcome.CancellationToken);
        }
    }
}
