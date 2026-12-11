namespace Ogooreck.Mcp;

public sealed record TestRunResult
{
    public required string Status { get; init; }
    public required int ExitCode { get; init; }
    public required string Runner { get; init; }
    public required string ResultsFrom { get; init; }
    public required string? LostDetails { get; init; }
    public required double Seconds { get; init; }
    public required int Attempts { get; init; }
    public required TestCounts Tests { get; init; }
    public required string[] Frameworks { get; init; }
    public required FailedTest[] FailedTests { get; init; }
    public required SlowTest[] SlowestTests { get; init; }
    public required DurationOutlier[] DurationOutliers { get; init; }
    public required BuildError[] BuildErrors { get; init; }
    public required BuildWarning[] BuildWarnings { get; init; }
    public required string[] RunErrors { get; init; }
    public required int Spans { get; init; }
    public required string SpansFile { get; init; }
    public required string[] OutputTail { get; init; }
    public required string[] RunningWhenAborted { get; init; }
    public required NeverEndedSpan[] NeverEnded { get; init; }
    public required Coverage[] Coverage { get; init; }
    public required string ResultsDirectory { get; init; }
}

public sealed record TestCounts(int Total, int Passed, int Failed, int Skipped);

public sealed record FailedTest(string Name, string? Message, string StackTrace, FailedRun[] Runs, string[] FailedTheSameWay);

public sealed record FailedRun(string Location, string Error, string SpanId);

public sealed record SlowTest(string Name, string Framework, double Seconds, double SpanSeconds);

public sealed record DurationOutlier(string Name, string Framework, double MinSeconds, double MedianSeconds, double MaxSeconds, double Ratio);

public sealed record BuildError(string Location, string Code, string Message);

public sealed record BuildWarning(string Location, string Code, string Message, int Count);

public sealed record NeverEndedSpan(string TraceId, string SpanId, string[] EndedChildren, string? WaitState = null);
