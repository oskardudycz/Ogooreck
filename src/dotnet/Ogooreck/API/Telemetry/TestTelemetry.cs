using System.Diagnostics;
using Ogooreck.Assertions;

namespace Ogooreck.API;

internal sealed class TestTelemetry(SpecificationSettings settings)
{
    private readonly Dictionary<string, int> traceIds = [];
    private int baseline;

    public bool IsOff => settings.Telemetry is TelemetryOff;

    public bool ChecksSpansOnce => settings.Telemetry is InProcessTelemetry;

    public bool ChecksMetricsOnce => settings.Telemetry is InProcessTelemetry or OtlpReceiver { WaitsForMetricsExport: true };

    public Task SpansArrived => settings.Spans.Next;

    public Task MeasurementsArrived => settings.Measurements.Next;

    public bool Traces(string traceId) => traceIds.ContainsKey(traceId);

    public bool SpansMayStillArrive =>
        settings.Telemetry is InProcessTelemetry source ? OpenSpans(source).Any() : !IsOff;

    public IEnumerable<string> OpenSpans(InProcessTelemetry source)
    {
        var open = source.Open();
        var continued = Continued([.. settings.Spans.Items(), .. open], traceIds.Keys);
        return open
            .Where(span => Traces(span.TraceId) || continued.Contains((span.TraceId, span.SpanId)))
            .Select(span => span.Name);
    }

    public HashSet<(string TraceId, string SpanId)> ContinuedSpans(ActivityTraceId traceId) =>
        Continued(settings.Spans.Items(), [traceId.ToHexString()]);

    public IEnumerable<ICatchUp> CatchUpsFor(IReadOnlyList<Expectation> expectations, Func<string> where)
    {
        if (settings.Telemetry is InProcessTelemetry source && expectations.Any(expectation => expectation.WaitsForSpans))
            yield return new SpansCatchUp(source, this, where);
        if (settings.Telemetry is OtlpReceiver { WaitsForMetricsExport: true } receiver
            && expectations.Any(expectation => expectation.WaitsForMetrics))
            yield return receiver.MetricsExport();
    }

    public void Add(ActivityTraceId traceId) => traceIds.TryAdd(traceId.ToHexString(), traceIds.Count);

    public IReadOnlyList<RecordedSpan> Spans()
    {
        var spans = settings.Spans.Items();
        var continued = Continued(spans, traceIds.Keys);
        return spans
            .Where(span => traceIds.ContainsKey(span.TraceId) || continued.Contains((span.TraceId, span.SpanId)))
            .OrderBy(span => traceIds.GetValueOrDefault(span.TraceId, traceIds.Count))
            .ToList();
    }

    private static HashSet<(string TraceId, string SpanId)> Continued(IReadOnlyList<RecordedSpan> spans,
        ICollection<string> stepTraceIds)
    {
        var distinct = spans.DistinctBy(span => (span.TraceId, span.SpanId)).ToList();
        var children = distinct.ToLookup(span => (span.TraceId, span.ParentSpanId));
        var linking = distinct
            .SelectMany(span => span.LinkedSpans.Select(link => (Link: link, Span: span)))
            .ToLookup(each => each.Link, each => each.Span);
        var pending = new Stack<RecordedSpan>(distinct.Where(span => span.LinkedTraceIds.Any(stepTraceIds.Contains)));
        var continued = new HashSet<(string TraceId, string SpanId)>();
        while (pending.TryPop(out var span))
        {
            if (!continued.Add((span.TraceId, span.SpanId)))
                continue;
            foreach (var next in children[(span.TraceId, span.SpanId)].Concat(linking[(span.TraceId, span.SpanId)]))
                pending.Push(next);
        }

        return continued;
    }

    public async Task TakeBaseline(CancellationToken ct)
    {
        await Collect("Before the When step", ct);
        baseline = settings.Measurements.Count();
    }

    public async Task<double> Increase(string where, string name, IReadOnlyDictionary<string, string> tags,
        CancellationToken ct)
    {
        if (settings.Telemetry is not OtlpReceiver { WaitsForMetricsExport: true })
            await Collect(where, ct);
        var counted = MatchingMeasurements(name, tags);

        var delta = counted
            .Where(each => !each.Measurement.IsCumulative && !each.BeforeBaseline)
            .Sum(each => each.Measurement.Value);

        var cumulative = counted
            .Where(each => each.Measurement.IsCumulative)
            .GroupBy(each => SeriesOf(each.Measurement))
            .Sum(series =>
            {
                var before = series.LastOrDefault(each => each.BeforeBaseline).Measurement?.Value ?? 0;
                return series.Last().Measurement.Value - before;
            });

        return delta + cumulative;
    }

    public async Task<double?> Value(string where, string name, IReadOnlyDictionary<string, string> tags,
        CancellationToken ct)
    {
        if (settings.Telemetry is not OtlpReceiver { WaitsForMetricsExport: true })
            await Collect(where, ct);
        var counted = MatchingMeasurements(name, tags);
        return counted.Count == 0
            ? null
            : counted.GroupBy(each => SeriesOf(each.Measurement)).Sum(series => series.Last().Measurement.Value);
    }

    private List<(RecordedMeasurement Measurement, bool BeforeBaseline)> MatchingMeasurements(string name,
        IReadOnlyDictionary<string, string> tags)
    {
        var measurements = settings.Measurements.Items();
        var continued = Continued(
            settings.Telemetry is InProcessTelemetry source ? [.. settings.Spans.Items(), .. source.Open()] : settings.Spans.Items(),
            traceIds.Keys);
        return measurements
            .Select((measurement, index) => (Measurement: measurement, BeforeBaseline: index < baseline))
            .Where(each => each.Measurement.Instrument == name && HasTags(each.Measurement, tags) && Counts(each.Measurement, continued))
            .ToList();
    }

    private async Task Collect(string where, CancellationToken ct)
    {
        using var deadlineTimer = new CancellationTokenSource(settings.Deadline, settings.Clock);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct, deadlineTimer.Token);
        try
        {
            await settings.Telemetry.Collect(deadline.Token);
        }
        catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
        {
            var hint = settings.Telemetry is OtlpReceiver { WaitsForMetricsExport: true }
                ? " With WaitForMetricsExport it waits for two metrics exports, and they did not arrive."
                : "";
            throw new AssertionException(
                $"{where}: the telemetry source {settings.Telemetry.GetType().Name} did not finish collecting within the deadline of {settings.Deadline}.{hint}",
                exception);
        }
    }

    private bool Counts(RecordedMeasurement measurement, HashSet<(string TraceId, string SpanId)> continued) =>
        measurement.TraceId is null
        || traceIds.ContainsKey(measurement.TraceId)
        || (measurement.SpanId is not null && continued.Contains((measurement.TraceId, measurement.SpanId)));

    private static bool HasTags(RecordedMeasurement measurement, IReadOnlyDictionary<string, string> tags) =>
        tags.All(tag => measurement.Tags.TryGetValue(tag.Key, out var value) && value == tag.Value);

    private static string SeriesOf(RecordedMeasurement measurement) =>
        SpanTree.Describe(measurement.Tags);
}
