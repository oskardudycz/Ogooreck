using System.Text.Json;
using Ogooreck.Assertions;

namespace Ogooreck.API;

internal static class PluginStart
{
    public static async Task<AssertionException?> Run(ICatchUp start, string step, string? name,
        SpecificationSettings settings, JsonSerializerOptions json, Diagnostics plugin, CancellationToken ct)
    {
        using var deadlineTimer = new CancellationTokenSource(settings.Deadline, settings.Clock);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct, deadlineTimer.Token);
        using var stopTimer = new CancellationTokenSource(settings.Deadline * 2, settings.Clock);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct, stopTimer.Token);
        var started = settings.Clock.GetTimestamp();
        var progress = new CatchUpProgress(_ => false, report => new AssertionException(report.DescribeFailure(json), report.Error!), plugin);
        var context = new CatchUpContext(progress, deadline.Token, () =>
        {
            var left = settings.Deadline - settings.Clock.GetElapsedTime(started);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        });

        var running = plugin.Within(async () =>
        {
            await start.CatchUp(context);
            progress.ThrowIfFailed();
        });
        await Task.WhenAny(progress.Unexpected, running, Task.Delay(Timeout.Infinite, deadline.Token));
        ct.ThrowIfCancellationRequested();
        if (running.IsCompletedSuccessfully)
            return null;
        var deadlinePassed = deadlineTimer.IsCancellationRequested;
        var failed = running.IsCompleted ? running : progress.Unexpected;
        await deadline.CancelAsync();
        await Task.WhenAny(running, Task.Delay(Timeout.Infinite, stopping.Token));
        _ = running.ContinueWith(task => task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        var kept = running.IsCompleted ? "" : " It kept running after Ogooreck cancelled it.";
        if (deadlinePassed)
            return new AssertionException($"{step}: plugin {name} didn't start within {settings.Deadline}.{kept}{progress.Describe()}");

        var exception = (await StepCatchUp.FailureOf(failed))!;
        return new AssertionException($"{step}: plugin {name} failed to start: {exception.Message}{kept}", exception);
    }
}
