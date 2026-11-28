namespace Ogooreck.Mcp;

internal sealed class SpanTree
{
    private const string OgooreckScope = "Ogooreck";
    private const string RunName = "Ogooreck Given/When/Then";
    private const string StepTraceId = "ogooreck.step.trace_id";
    private const string TestCaseName = "test.case.name";

    private readonly Dictionary<string, CollectedSpan> byId;
    private readonly ILookup<string, CollectedSpan> childrenOf;
    private readonly ILookup<string, CollectedSpan> stepsOfAppTrace;

    public SpanTree(IReadOnlyList<CollectedSpan> spans)
    {
        Spans = spans;
        byId = spans.GroupBy(span => span.SpanId).ToDictionary(group => group.Key, group => group.First());
        childrenOf = spans.Where(span => span.ParentSpanId is not null).ToLookup(span => span.ParentSpanId!);
        stepsOfAppTrace = spans.Where(span => span.Attributes.ContainsKey(StepTraceId))
            .ToLookup(span => span.Attribute(StepTraceId)!);
    }

    public IReadOnlyList<CollectedSpan> Spans { get; }

    public IEnumerable<CollectedSpan> Runs => Spans.Where(IsRun);

    public IEnumerable<CollectedSpan> Steps => Spans.Where(span =>
        span.Scope == OgooreckScope && Parent(span) is { Scope: OgooreckScope });

    public IEnumerable<CollectedSpan> ChildrenOf(CollectedSpan span) => childrenOf[span.SpanId];

    public IEnumerable<CollectedSpan> PartsOf(CollectedSpan span) =>
        IsTest(span) ? ChildrenOf(span).Concat(SpansOfTest(span)) : ChildrenOf(span);

    public IEnumerable<CollectedSpan> SpansOfTest(CollectedSpan test) =>
        Spans.Where(span => span.Attribute(TestCaseName) == test.Name && !IsTest(span)
                            && Parent(span)?.Attribute(TestCaseName) != test.Name
                            && span.Start < test.End && span.End > test.Start);

    public TimeSpan CoveredBySpansOf(CollectedSpan test)
    {
        var covered = TimeSpan.Zero;
        var cursor = test.Start;
        foreach (var span in SpansOfTest(test).OrderBy(span => span.Start))
        {
            var from = new[] { span.Start, cursor }.Max();
            var to = new[] { span.End, test.End }.Min();
            covered += new[] { to - from, TimeSpan.Zero }.Max();
            cursor = new[] { cursor, to }.Max();
        }

        return covered;
    }

    public string[] TestsRunningUnderSpansThatNeverEnded() =>
        OgooreckSpansUnderSpansThatNeverEnded().SelectMany(children => children)
            .Select(span => span.Attribute(TestCaseName)).OfType<string>().Distinct().ToArray();

    public static bool IsTest(CollectedSpan span) =>
        span.Scope == McpTracing.Source.Name && span.Attributes.ContainsKey("test.framework");

    public IEnumerable<CollectedSpan> AppRootsOf(CollectedSpan step) =>
        step.Attribute(StepTraceId) is { } traceId
            ? Spans.Where(span => span.TraceId == traceId && Parent(span) is null).OrderBy(span => span.Start)
            : [];

    public IEnumerable<CollectedSpan> RequestStepsOf(CollectedSpan run) =>
        Spans.Where(span => span.Attributes.ContainsKey(StepTraceId) && RunOf(span)!.SpanId == run.SpanId)
            .OrderBy(span => span.Start);

    public IEnumerable<CollectedSpan> AppSpansOf(CollectedSpan step) =>
        Spans.Where(span => span.TraceId == step.Attribute(StepTraceId)).OrderBy(span => span.Start);

    public IEnumerable<CollectedSpan> AncestorsOf(CollectedSpan span)
    {
        for (var parent = Parent(span); parent is not null; parent = Parent(parent))
            yield return parent;
    }

    public IEnumerable<CollectedSpan> DescendantsOf(CollectedSpan span) =>
        ChildrenOf(span).SelectMany(child => DescendantsOf(child).Prepend(child));

    public IEnumerable<IGrouping<string, CollectedSpan>> OgooreckSpansUnderSpansThatNeverEnded() =>
        Spans.Where(span => span.Scope == OgooreckScope && span.ParentSpanId is not null && !byId.ContainsKey(span.ParentSpanId))
            .OrderBy(span => span.Start)
            .GroupBy(span => span.ParentSpanId!);

    public CollectedSpan? RunOf(CollectedSpan span)
    {
        var current = span;
        while (!IsRun(current))
        {
            var parent = Parent(current);
            if (parent is null)
                return stepsOfAppTrace[current.TraceId].Select(RunOf).FirstOrDefault();
            current = parent;
        }

        return current;
    }

    public string[] PathOf(CollectedSpan span)
    {
        var path = new List<string>();
        for (var current = span; current is not null; current = Parent(current))
            path.Insert(0, current.Name);
        return [.. path];
    }

    public static string? TestOf(CollectedSpan? run) => run?.Attribute("code.function.name");

    private CollectedSpan? Parent(CollectedSpan span) =>
        span.ParentSpanId is not null && byId.TryGetValue(span.ParentSpanId, out var parent) ? parent : null;

    private static bool IsRun(CollectedSpan span) => span.Scope == OgooreckScope && span.Name == RunName;
}
