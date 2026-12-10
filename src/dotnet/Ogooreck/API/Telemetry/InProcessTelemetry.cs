using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Numerics;

namespace Ogooreck.API;

internal sealed class InProcessTelemetry: ITelemetrySource
{
    private ActivityListener? activities;
    private MeterListener? meters;
    private Recorded<RecordedMeasurement>? recorded;
    private Dictionary<string, RecordedMeasurement>? observed;
    private readonly Lock collecting = new();
    private readonly Lock opening = new();
    private readonly Dictionary<ActivitySpanId, Activity> open = [];
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Changed
    {
        get
        {
            lock (opening)
                return changed.Task;
        }
    }

    public IReadOnlyList<RecordedSpan> Open()
    {
        lock (opening)
            return
            [
                .. open.Values.OrderBy(span => span.StartTimeUtc)
                    .Select(span => SpanOf(span, new Dictionary<string, string>()))
            ];
    }

    public void Attach(Recorded<RecordedSpan> spans, Recorded<RecordedMeasurement> measurements)
    {
        activities = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activity => Opening(() => open[activity.SpanId] = activity),
            ActivityStopped = activity =>
            {
                spans.Add(SpanOf(activity));
                Opening(() => open.Remove(activity.SpanId));
            }
        };
        ActivitySource.AddActivityListener(activities);

        recorded = measurements;
        meters = new MeterListener
        {
            InstrumentPublished = (instrument, listener) => listener.EnableMeasurementEvents(instrument, measurements)
        };
        meters.SetMeasurementEventCallback<byte>(Record);
        meters.SetMeasurementEventCallback<short>(Record);
        meters.SetMeasurementEventCallback<int>(Record);
        meters.SetMeasurementEventCallback<long>(Record);
        meters.SetMeasurementEventCallback<float>(Record);
        meters.SetMeasurementEventCallback<double>(Record);
        meters.SetMeasurementEventCallback<decimal>(Record);
        meters.Start();
    }

    public Task Collect(CancellationToken ct)
    {
        if (meters is null || recorded is null)
            return Task.CompletedTask;

        lock (collecting)
        {
            observed = [];
            try
            {
                meters.RecordObservableInstruments();
                foreach (var total in observed.Values)
                    recorded.Add(total);
            }
            finally
            {
                observed = null;
            }
        }

        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        activities?.Dispose();
        meters?.Dispose();
        return ValueTask.CompletedTask;
    }

    private void Opening(Action change)
    {
        TaskCompletionSource signalled;
        lock (opening)
        {
            change();
            signalled = changed;
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        signalled.SetResult();
    }

    internal static string StringOf(object? value) =>
        value switch
        {
            null => "null",
            string text => text,
            bool flag => flag ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => $"{value}"
        };

    private static RecordedSpan SpanOf(Activity activity) =>
        SpanOf(activity, activity.TagObjects.ToDictionary(tag => tag.Key, tag => StringOf(tag.Value)));

    private static RecordedSpan SpanOf(Activity activity, IReadOnlyDictionary<string, string> attributes)
    {
        var links = activity.Links
            .Select(link => (TraceId: link.Context.TraceId.ToHexString(), SpanId: link.Context.SpanId.ToHexString()))
            .ToList();
        return new RecordedSpan(activity.TraceId.ToHexString(),
            activity.SpanId.ToHexString(),
            activity.ParentSpanId == default ? null : activity.ParentSpanId.ToHexString(),
            activity.DisplayName,
            attributes)
        {
            LinkedTraceIds = [.. links.Select(link => link.TraceId)],
            LinkedSpans = links
        };
    }

    private void Record<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags,
        object? state) where T : struct, INumberBase<T>
    {
        var tagValues = new Dictionary<string, string>();
        foreach (var tag in tags)
            tagValues[tag.Key] = StringOf(tag.Value);

        var span = instrument.IsObservable ? null : Activity.Current;
        var measurement = new RecordedMeasurement(
            instrument.Name,
            tagValues,
            instrument is Histogram<T> ? 1 : double.CreateTruncating(value),
            span?.TraceId.ToHexString(),
            instrument.IsObservable || instrument is Gauge<T>)
        {
            SpanId = span?.SpanId.ToHexString()
        };

        if (!instrument.IsObservable || observed is null)
        {
            ((Recorded<RecordedMeasurement>)state!).Add(measurement);
            return;
        }

        var series = $"{instrument.Name} {SpanTree.Describe(tagValues)}";
        observed[series] = observed.TryGetValue(series, out var sum)
            ? sum with { Value = sum.Value + measurement.Value }
            : measurement;
    }
}
