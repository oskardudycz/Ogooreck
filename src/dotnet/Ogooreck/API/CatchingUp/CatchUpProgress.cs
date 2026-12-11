using Ogooreck.Assertions;

namespace Ogooreck.API;

internal sealed class CatchUpProgress(Func<ConsumerReport, bool> expected, Func<ConsumerReport, AssertionException> fail,
    Diagnostics waitSpan)
{
    private readonly Lock gate = new();
    private readonly List<string> firstReported = [];
    private readonly Dictionary<string, (CatchUpContext Reporter, string Progress)> behind = [];
    private readonly List<ConsumerReport> failures = [];
    private readonly List<ConsumerReport> skips = [];
    private readonly List<AssertionException> raised = [];
    private readonly TaskCompletionSource unexpected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Diagnostics waitSpan = waitSpan;
    private string lastEmitted = "";

    public Task Unexpected => unexpected.Task;

    public IReadOnlyList<ConsumerReport> Failures
    {
        get
        {
            lock (gate)
                return [.. failures];
        }
    }

    public IReadOnlyList<ConsumerReport> Skips
    {
        get
        {
            lock (gate)
                return [.. skips];
        }
    }

    public void WaitUnder(Diagnostics span)
    {
        lock (gate)
        {
            waitSpan = span;
            lastEmitted = "";
        }
    }

    public void NotCaughtUp(CatchUpContext reporter, string consumer, string progress)
    {
        (Diagnostics Span, string State)? emit = null;
        lock (gate)
        {
            if (!firstReported.Contains(consumer))
                firstReported.Add(consumer);
            behind[consumer] = (reporter, progress);
            emit = NextWaitState();
        }

        if (emit is { } state)
            state.Span.WaitState(state.State);
    }

    public void CaughtUp(string consumer)
    {
        (Diagnostics Span, string State)? emit = null;
        lock (gate)
        {
            behind.Remove(consumer);
            emit = NextWaitState();
        }

        if (emit is { } state)
            state.Span.WaitState(state.State);
    }

    public void Skipped(ConsumerReport report)
    {
        lock (gate)
            skips.Add(report);
    }

    public void Failed(ConsumerReport report)
    {
        lock (gate)
        {
            behind.Remove(report.Consumer);
            failures.Add(report);
        }

        if (expected(report))
            return;
        var failure = fail(report);
        lock (gate)
            raised.Add(failure);
        unexpected.TrySetException(failure);
    }

    public bool Raised(Exception exception)
    {
        lock (gate)
            return raised.Contains(exception);
    }

    public void ThrowIfFailed()
    {
        lock (gate)
            if (raised.Count > 0)
                throw raised[0];
    }

    public void Returned(CatchUpContext reporter)
    {
        lock (gate)
            foreach (var consumer in behind.Where(entry => entry.Value.Reporter == reporter).Select(entry => entry.Key).ToArray())
                behind.Remove(consumer);
    }

    public string Describe()
    {
        lock (gate)
            return DescribeLocked();
    }

    private string DescribeLocked() =>
        string.Concat(firstReported.Where(behind.ContainsKey).Select(consumer => $" {consumer}: {behind[consumer].Progress}."));

    private (Diagnostics Span, string State)? NextWaitState()
    {
        var current = DescribeLocked();
        if (current.Length == 0 || current == lastEmitted)
            return null;
        lastEmitted = current;
        return (waitSpan, current.TrimStart());
    }
}
