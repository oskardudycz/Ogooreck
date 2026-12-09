using System.Diagnostics;
using Ogooreck.Assertions;

namespace Ogooreck.API;

internal sealed class RecordingSource(object recorded, Func<IReadOnlyList<Observed>> observe, Func<int> count, Func<Task> next,
    bool hasCatchUp, RecordingRole role)
{
    public RecordingRole Role { get; } = role;

    public object Recorded { get; } = recorded;

    public bool HasCatchUp { get; } = hasCatchUp;

    public int Count => count();

    public Task Next => next();

    public static RecordingSource For<T>(Recorded<T> recorded, Func<T, Observed> read, bool hasCatchUp,
        RecordingRole role = RecordingRole.Published) =>
        new(recorded, () => recorded.Items().Select(read).ToList(), recorded.Count, () => recorded.Next, hasCatchUp, role);

    public IReadOnlyList<Observed> ObservedOf(Outcome outcome) =>
        Known(outcome.WhenTraceId, outcome.Telemetry, $"{outcome.When}: a message of the When step");

    public IReadOnlyList<Observed> ObservedOf(ActivityTraceId traceId, TestTelemetry telemetry, string phase) =>
        Known(traceId, telemetry, $"{phase}: a message of the step");

    private List<Observed> Known(ActivityTraceId traceId, TestTelemetry telemetry, string aMessageOf)
    {
        var continued = telemetry.ContinuedSpans(traceId);
        var observed = observe().Where(item => ActivityContext.TryParse(item.Traceparent, null, out var context)
            && (context.TraceId == traceId
                || continued.Contains((context.TraceId.ToHexString(), context.SpanId.ToHexString())))).ToList();
        if (observed.Select(item => item.Message).OfType<UnknownMessage>().FirstOrDefault() is { } unknown)
            throw new AssertionException(
                $"{aMessageOf} has an unknown type: its {unknown.HeaderName} header is {unknown.TypeHeader ?? "missing"}, and the listed types are {(unknown.ListedTypes.Count == 0 ? "none" : string.Join(", ", unknown.ListedTypes.Select(type => type.Name)))}. List its type with MessageTypes(...).");
        return observed;
    }

    public IReadOnlyList<object> MessagesOf(Outcome outcome) =>
        ObservedOf(outcome).Select(observed => observed.Message).ToList();
}
