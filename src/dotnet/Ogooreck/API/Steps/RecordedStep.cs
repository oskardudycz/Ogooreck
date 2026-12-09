using System.Diagnostics;

namespace Ogooreck.API;

/// <summary>
/// A step that ran before the one reading it, as <see cref="StepContext.Steps"/> lists it: every request it sent, each with its response, and the messages and events it caused.
/// Reach for it when <see cref="StepContext.Responses"/>, which keeps only the response each step returned, is not enough, such as for a request a step sent before the one it returned.
/// </summary>
/// <example>
/// <code>
/// Get(ctx =&gt; ctx.Steps[0].Requests[0].Response.Headers.Location!.OriginalString)
/// </code>
/// </example>
public sealed class RecordedStep
{
    private readonly Lock gate = new();
    private readonly List<Sent> sent = [];
    private readonly IReadOnlyList<RecordingSource> recordings;
    private readonly TestTelemetry telemetry;
    private readonly TimeProvider clock;

    internal RecordedStep(string phase, IReadOnlyList<RecordingSource> recordings, TestTelemetry telemetry, TimeProvider clock)
    {
        Phase = phase;
        this.recordings = recordings;
        this.telemetry = telemetry;
        this.clock = clock;
    }

    internal string Phase { get; }

    internal ActivityTraceId TraceId { get; set; }

    /// <summary>
    /// Every request the step sent, each with its response, in the order the responses arrived.
    /// An <c>Eventually</c> step has one per attempt, and an action, publish or append step has none.
    /// </summary>
    /// <example>
    /// <code>
    /// ctx.Steps[^1].Requests.Select(sent =&gt; sent.Response.StatusCode)
    /// </code>
    /// </example>
    public IReadOnlyList<(HttpRequestMessage Request, HttpResponseMessage Response)> Requests =>
        [.. SentSoFar().Select(one => (one.Request, one.Response))];

    /// <summary>
    /// The messages the app published during the step, from the same recorders that <c>ExpectPublished</c> checks.
    /// For an <c>Eventually</c> step, they are the messages of its final attempt. Reading them fails, naming the type and the listed ones, when one has a type the message reader doesn't list.
    /// </summary>
    /// <example>
    /// <code>
    /// Assert.Equal&lt;object&gt;([new OrderPlaced(cartId)], ctx.Steps[0].Published)
    /// </code>
    /// </example>
    public IReadOnlyList<object> Published => MessagesOf(RecordingRole.Published);

    /// <summary>
    /// The events the app appended during the step, from the same recorders that <c>ExpectAppended</c> checks.
    /// For an <c>Eventually</c> step, they are the events of its final attempt. Reading them fails, naming the type and the listed ones, when one has a type the message reader doesn't list.
    /// </summary>
    /// <example>
    /// <code>
    /// Assert.Equal&lt;object&gt;([new CartClosed(cartId)], ctx.Steps[0].Appended)
    /// </code>
    /// </example>
    public IReadOnlyList<object> Appended => MessagesOf(RecordingRole.Appended);

    internal IEnumerable<(Uri RequestUri, HttpResponseMessage Response, DateTimeOffset Received)> Received =>
        SentSoFar().Select(one => (one.Request.RequestUri!, one.Response, one.Received));

    internal void Add(HttpRequestMessage request, HttpResponseMessage response)
    {
        var received = clock.GetUtcNow();
        lock (gate)
            sent.Add(new Sent(request, response, received));
    }

    private Sent[] SentSoFar()
    {
        lock (gate)
            return [.. sent];
    }

    private IReadOnlyList<object> MessagesOf(RecordingRole role) =>
        [.. recordings.Where(recording => recording.Role == role).SelectMany(recording => recording.ObservedOf(TraceId, telemetry, Phase)).Select(observed => observed.Message)];

    private sealed record Sent(HttpRequestMessage Request, HttpResponseMessage Response, DateTimeOffset Received);
}
