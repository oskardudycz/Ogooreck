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

    public IEnumerable<ICatchUp> CatchUpsFor(IReadOnlyList<Expectation> expectations, Func<string> where)
    {
        if (settings.Telemetry is InProcessTelemetry source && expectations.Any(expectation => expectation.WaitsForSpans))
            yield return new SpansCatchUp(source, this, where);
        if (settings.Telemetry is OtlpReceiver { WaitsForMetricsExport: true } receiver
            && expectations.Any(expectation => expectation.WaitsForMetrics))
            yield return receiver.MetricsExport();
    }

    public void Add(ActivityTraceId traceId) => traceIds.TryAdd(traceId.ToHexString(), traceIds.Count);

    public IReadOnlyList<RecordedSpan> Spans() =>
        settings.Spans.Items()
            .Where(span => traceIds.ContainsKey(span.TraceId))
            .OrderBy(span => traceIds[span.TraceId])
            .ToList();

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
        var measurements = settings.Measurements.Items();
        var counted = measurements
            .Select((measurement, index) => (Measurement: measurement, BeforeBaseline: index < baseline))
            .Where(each => each.Measurement.Instrument == name && HasTags(each.Measurement, tags) && Counts(each.Measurement))
            .ToList();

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

    private bool Counts(RecordedMeasurement measurement) =>
        measurement.TraceId is null || traceIds.ContainsKey(measurement.TraceId);

    private static bool HasTags(RecordedMeasurement measurement, IReadOnlyDictionary<string, string> tags) =>
        tags.All(tag => measurement.Tags.TryGetValue(tag.Key, out var value) && value == tag.Value);

    private static string SeriesOf(RecordedMeasurement measurement) =>
        SpanTree.Describe(measurement.Tags);
}
