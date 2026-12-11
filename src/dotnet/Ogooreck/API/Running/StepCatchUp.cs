using System.Runtime.ExceptionServices;
using System.Text.Json;
using Ogooreck.Assertions;

namespace Ogooreck.API;

internal sealed class StepCatchUp: IDisposable
{
    private readonly SpecificationSettings settings;
    private readonly RunApps apps;
    private readonly CancellationToken ct;
    private readonly JsonSerializerOptions json;
    private readonly CancellationTokenSource deadlineTimer;
    private readonly CancellationTokenSource deadline;
    private readonly CancellationTokenSource stopping;
    private readonly CancellationTokenSource stopTimer;
    private readonly CancellationTokenSource stopWait;
    private readonly CatchUpProgress progress;
    private readonly Dictionary<object, CatchUpContext> contexts = [];
    private CancellationTokenRegistration deadlineRegistration;
    private long? deadlineStarted;

    public StepCatchUp(SpecificationSettings settings, RunApps apps, JsonSerializerOptions json, Func<ConsumerReport, bool> expected,
        Func<string> where, Diagnostics stepSpan, CancellationToken ct)
    {
        this.settings = settings;
        this.apps = apps;
        this.ct = ct;
        this.json = json;
        deadlineTimer = new CancellationTokenSource(Timeout.InfiniteTimeSpan, settings.Clock);
        deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stopping = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        stopTimer = new CancellationTokenSource(Timeout.InfiniteTimeSpan, settings.Clock);
        stopWait = CancellationTokenSource.CreateLinkedTokenSource(ct, stopTimer.Token);
        progress = new CatchUpProgress(expected,
            report => new AssertionException($"{where()}: {report.DescribeFailure(json)}", report.Error!), stepSpan);
    }

    public bool StepFinished { get; private set; }

    public IReadOnlyList<ConsumerReport> Failures => progress.Failures;

    public IReadOnlyList<ConsumerReport> Skips => progress.Skips;

    public string[] Skipped => [.. progress.Skips.Select(skip => skip.DescribeSkip(json))];

    private bool DeadlinePassed => deadline.IsCancellationRequested && !ct.IsCancellationRequested;

    public async Task RunStep(Func<CancellationToken, Task> step, Func<string> where)
    {
        var aroundSteps = apps.AroundSteps;
        if (aroundSteps.Length == 0)
        {
            await step(ct);
            StepFinished = true;
            StartDeadline();
            return;
        }

        Exception? stepError = null;
        var calls = 0;
        Func<CancellationToken, Task> once = async token =>
        {
            if (Interlocked.Increment(ref calls) > 1)
                throw new AssertionException(
                    $"{where()}: the catch-up around the step called it again; it must call the step exactly once.");
            try
            {
                using var stepCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, token);
                await step(stepCancellation.Token);
                StepFinished = true;
            }
            catch (Exception exception)
            {
                stepError = exception;
                throw;
            }
            finally
            {
                StartDeadline();
            }
        };
        var wrapped = once;
        foreach (var tracker in Enumerable.Reverse(aroundSteps))
        {
            var inner = wrapped;
            wrapped = _ => Tracked(tracker, inner);
        }

        var running = wrapped(stopping.Token);
        var deadlinePassing = Task.Delay(Timeout.Infinite, deadline.Token);
        var finished = await Task.WhenAny(progress.Unexpected, running, deadlinePassing);
        var completed = finished != deadlinePassing;
        var failure = completed ? await FailureOf(finished) : null;
        var stopped = running.IsCompleted || await Stopped([running]);

        if (ct.IsCancellationRequested)
            ExceptionDispatchInfo.Throw(failure ?? new OperationCanceledException(ct));
        if (calls == 0)
            throw failure is null
                ? new AssertionException(
                    $"{where()}: the catch-up around the step returned without running the step; it must call the step exactly once.")
                : new AssertionException($"{where()}: the catch-up around the step failed before running the step: {failure.Message}", failure);
        if (calls > 1)
            throw new AssertionException(
                $"{where()}: the catch-up around the step called the step {calls} times; it must call the step exactly once. The step ran once.");
        if (stepError is not null)
            ExceptionDispatchInfo.Throw(stepError);
        if (failure is not null && progress.Raised(failure))
        {
            await stopping.CancelAsync();
            throw failure;
        }

        if (!completed || failure is not null && DeadlinePassed)
            throw DidNotCatchUp(where(), failure, stopped);
        if (failure is not null)
            throw new AssertionException($"{where()}: the catch-up around the step failed: {failure.Message}", failure);
    }

    public async Task AfterStep(string where, ICatchUp[] stepCatchUps, Diagnostics catchUpSpan)
    {
        progress.WaitUnder(catchUpSpan);
        ICatchUp[] catchUps = [.. apps.CatchUps, .. stepCatchUps];
        if (catchUps.Length == 0)
            return;

        while (true)
        {
            var before = apps.RecordedCount;
            var running = catchUps.Select(CaughtUp).ToArray();
            var pending = running.ToList();
            var deadlinePassing = Task.Delay(Timeout.Infinite, deadline.Token);
            while (pending.Count > 0)
            {
                var finished = await Task.WhenAny([progress.Unexpected, .. pending, deadlinePassing]);
                var failure = await FailureOf(finished);
                if (failure is null)
                {
                    pending.Remove(finished);
                    continue;
                }

                var stopped = await Stopped(pending);
                if (progress.Raised(failure))
                    throw failure;

                ct.ThrowIfCancellationRequested();
                if (DeadlinePassed)
                    throw DidNotCatchUp(where, failure, stopped);
                throw new AssertionException(
                    $"{where}: catch-up function {Array.IndexOf(running, finished) + 1} of {catchUps.Length} failed: {failure.Message}",
                    failure);
            }

            if (apps.RecordedCount == before)
                return;
            ct.ThrowIfCancellationRequested();
            if (DeadlinePassed)
                throw KeptProducing(where);
        }
    }

    public void Dispose()
    {
        deadlineRegistration.Dispose();
        stopWait.Dispose();
        stopTimer.Dispose();
        stopping.Dispose();
        deadline.Dispose();
        deadlineTimer.Dispose();
    }

    public static async Task<Exception?> FailureOf(Task task)
    {
        try
        {
            await task;
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private async Task CaughtUp(ICatchUp catchUp)
    {
        var context = ContextOf(catchUp);
        await catchUp.CatchUp(context);
        context.Returned();
        progress.ThrowIfFailed();
    }

    private async Task Tracked(IStepTracker tracker, Func<CancellationToken, Task> step)
    {
        var context = ContextOf(tracker);
        await tracker.Track(step, context);
        context.Returned();
        progress.ThrowIfFailed();
    }

    private CatchUpContext ContextOf(object catchUp)
    {
        lock (contexts)
        {
            if (!contexts.TryGetValue(catchUp, out var context))
                contexts[catchUp] = context = new CatchUpContext(progress, stopping.Token, TimeLeft);
            return context;
        }
    }

    private TimeSpan TimeLeft()
    {
        if (deadlineStarted is not { } started)
            return settings.Deadline;
        var left = settings.Deadline - settings.Clock.GetElapsedTime(started);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    private void StartDeadline()
    {
        deadlineStarted = settings.Clock.GetTimestamp();
        deadlineRegistration = deadlineTimer.Token.Register(deadline.Cancel);
        deadlineTimer.CancelAfter(settings.Deadline);
        stopTimer.CancelAfter(settings.Deadline * 2);
    }

    private async Task<bool> Stopped(IReadOnlyCollection<Task> tasks)
    {
        await stopping.CancelAsync();
        if (deadlineStarted is null)
            stopTimer.CancelAfter(settings.Deadline);
        var all = Task.WhenAll(tasks);
        await Task.WhenAny(all, Task.Delay(Timeout.Infinite, stopWait.Token));
        Observe([all, .. tasks]);
        return all.IsCompleted;
    }


    private static void Observe(IEnumerable<Task> tasks)
    {
        foreach (var task in tasks)
            _ = task.ContinueWith(running => running.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }

    private AssertionException DidNotCatchUp(string where, Exception? exception, bool stopped)
    {
        var kept = stopped ? "" : " A catch-up kept running after Ogooreck cancelled it.";
        var message = $"{where}: the app didn't catch up within {settings.Deadline}.{kept}{progress.Describe()}";
        return exception is null or OperationCanceledException
            ? new AssertionException(message)
            : new AssertionException($"{message} The catch-up reported: {exception.Message}", exception);
    }

    private AssertionException KeptProducing(string where) =>
        new($"The application kept producing messages for longer than {settings.Deadline} after the {where}.");
}
