using System.ComponentModel;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Ogooreck.Mcp;

[McpServerToolType]
public sealed class CriticalPathTool(CollectedSpans collected)
{
    [McpServerTool(Name = "ogooreck_critical_path", Title = "Critical path", ReadOnly = true, OpenWorld = false,
        UseStructuredContent = true)]
    [Description("Shows what the time of a span of the last ogooreck_test_run went on: its critical path, the chain of the spans under it that ended last, one after another, from its end back to its start, as the critical path of Jaeger, Grafana Tempo and Uber's CRISP. Spans that ran beside the path, such as tests running in parallel, are left out, because shortening them doesn't shorten the span. Each part of a span that none of its spans on the path covers is a Self segment: work without spans of its own, such as a build, a process start or waiting for a lock. Without a pattern it shows the longest span, the dotnet test of the run, whose parts are the tests; the parts of a test are the spans that carry its name in test.case.name, such as its Ogooreck runs, and their spans. Use it to see why a run or a test took so long.")]
    public async Task<CriticalPathResult> CriticalPath(
        [Description("Regular expression for the span name or span id, matched ignoring case, for example the name of a slow test from ogooreck_test_run. The first span by start that matches is shown. Without it, the longest span.")] string? pattern = null,
        [Description("How deep to follow the path under the span. Deeper spans count as one segment.")] int depth = 3,
        [Description("How many segments to return, in the order they ran.")] int limit = 50,
        [Description("Path of a JSON file to write all segments to instead of returning them. Use it for big runs, then search the file.")] string? filename = null,
        CancellationToken ct = default)
    {
        var tree = new SpanTree(collected.All());
        var span = Matching(tree, pattern);
        var segments = new List<PathSegment>();
        Walk(tree, span, span.Start, span.End, span, 0, depth, segments);
        var self = segments.Where(segment => segment.Self).Sum(segment => segment.Milliseconds);

        return filename is null
            ? new CriticalPathResult(Segment(span, span, span.Start, span.End, 0, false), self, segments.Count,
                segments.Take(limit).ToArray(), null)
            : new CriticalPathResult(Segment(span, span, span.Start, span.End, 0, false), self, segments.Count, [],
                await JsonFiles.Write(filename, segments, ct));
    }

    private static CollectedSpan Matching(SpanTree tree, string? pattern)
    {
        if (pattern is null)
            return tree.Spans.MaxBy(span => span.Duration)
                   ?? throw new McpException("No spans to follow. Run ogooreck_test_run first.");

        var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return tree.Spans.Where(span => regex.IsMatch(span.Name) || regex.IsMatch(span.SpanId)).MinBy(span => span.Start)
               ?? throw new McpException($"No span matches {pattern}.");
    }

    private static void Walk(SpanTree tree, CollectedSpan span, DateTimeOffset start, DateTimeOffset end,
        CollectedSpan root, int level, int depth, List<PathSegment> segments)
    {
        if (level > 0)
            segments.Add(Segment(span, root, start, end, level, false));
        if (level == depth)
            return;

        DateTimeOffset Within(DateTimeOffset time) => new[] { new[] { time, start }.Max(), end }.Min();
        var parts = tree.PartsOf(span).Select(part => new PathPart(part, Within(part.Start), Within(part.End))).ToList();
        var path = new Stack<PathPart>();
        var cursor = end;
        while (parts.Where(part => part.End <= cursor).MaxBy(part => part.End) is { } last)
        {
            path.Push(last);
            cursor = last.Start;
            parts.Remove(last);
            parts.RemoveAll(part => part.End > cursor);
        }

        var from = start;
        foreach (var part in path)
        {
            SelfBetween(span, root, from, part.Start, level + 1, segments);
            Walk(tree, part.Span, part.Start, part.End, root, level + 1, depth, segments);
            from = part.End;
        }

        SelfBetween(span, root, from, end, level + 1, segments);
    }

    private sealed record PathPart(CollectedSpan Span, DateTimeOffset Start, DateTimeOffset End);

    private static void SelfBetween(CollectedSpan span, CollectedSpan root, DateTimeOffset from, DateTimeOffset to,
        int level, List<PathSegment> segments)
    {
        if (to > from)
            segments.Add(Segment(span, root, from, to, level, true));
    }

    private static PathSegment Segment(CollectedSpan span, CollectedSpan root, DateTimeOffset from, DateTimeOffset to,
        int level, bool self) =>
        new(span.Name, span.Service, span.SpanId, level, (from - root.Start).TotalMilliseconds, (to - from).TotalMilliseconds, self);
}

public sealed record CriticalPathResult(PathSegment Span, double SelfMilliseconds, int Total, PathSegment[] Segments, string? File);

public sealed record PathSegment(string Name, string Service, string SpanId, int Depth, double StartMilliseconds,
    double Milliseconds, bool Self);
