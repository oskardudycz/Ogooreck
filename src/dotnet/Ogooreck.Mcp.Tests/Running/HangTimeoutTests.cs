using System.Text.Json.Nodes;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;

namespace Ogooreck.Mcp.Tests.Running;

public class HangTimeoutTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task NonOgooreckSpans_DoNotArmTheHangTimeout()
    {
        var spans = new CollectedSpans();
        await using var receiver = SpanReceiver.Start(spans);
        var clock = new TestClock();
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = false;
        var watching = new TestRunner(receiver, spans, clock).StoppedWhenSilent(() => stopped = true, exited.Task, Limit, ct);

        await Send(receiver, spans, Span("MyApp", "GET /products"));
        clock.Advance(TimeSpan.FromHours(1));
        exited.SetResult();

        Assert.False(await watching);
        Assert.False(stopped);
    }

    [Fact]
    public async Task ProgressSpan_ResetsTheHangTimeout()
    {
        var spans = new CollectedSpans();
        await using var receiver = SpanReceiver.Start(spans);
        var clock = new TestClock();
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = false;
        var watching = new TestRunner(receiver, spans, clock).StoppedWhenSilent(() => stopped = true, exited.Task, Limit, ct);

        var armed = clock.NextTimer;
        await Send(receiver, spans, Span("Ogooreck", "Before"));
        await armed.WaitAsync(ct);

        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.False(watching.IsCompleted);

        var reset = clock.NextTimer;
        await Send(receiver, spans, Span("Ogooreck", "Given"));
        await reset.WaitAsync(ct);

        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.False(watching.IsCompleted);

        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.True(await watching.WaitAsync(ct));
        Assert.True(stopped);
    }

    [Fact]
    public async Task WaitStateSpan_DoesNotResetTheHangTimeout()
    {
        var spans = new CollectedSpans();
        await using var receiver = SpanReceiver.Start(spans);
        var clock = new TestClock();
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = false;
        var watching = new TestRunner(receiver, spans, clock).StoppedWhenSilent(() => stopped = true, exited.Task, Limit, ct);

        var armed = clock.NextTimer;
        await Send(receiver, spans, Span("Ogooreck", "Before"));
        await armed.WaitAsync(ct);

        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.False(watching.IsCompleted);

        var continued = clock.NextTimer;
        await Send(receiver, spans, Span("Ogooreck", "wait state",
            new Dictionary<string, JsonNode> { ["ogooreck.wait.progress"] = "OrderStatus projection: processed up to event 2 of 5." }));
        await continued.WaitAsync(ct);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(watching.IsCompleted);

        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.True(await watching.WaitAsync(ct));
        Assert.True(stopped);
    }

    [Fact]
    public async Task ExitingBeforeTheHangTimeout_DoesNotStopTheRun()
    {
        var spans = new CollectedSpans();
        await using var receiver = SpanReceiver.Start(spans);
        var clock = new TestClock();
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = false;
        var watching = new TestRunner(receiver, spans, clock).StoppedWhenSilent(() => stopped = true, exited.Task, Limit, ct);

        var armed = clock.NextTimer;
        await Send(receiver, spans, Span("Ogooreck", "Before"));
        await armed.WaitAsync(ct);

        clock.Advance(TimeSpan.FromSeconds(4));
        exited.SetResult();

        Assert.False(await watching.WaitAsync(ct));
        Assert.False(stopped);
    }

    private async Task Send(SpanReceiver receiver, CollectedSpans spans, CollectedSpan span)
    {
        spans.Add([span]);
        using var client = new HttpClient();
        using var content = new ByteArrayContent([]);
        using var response = await client.PostAsync(new Uri(receiver.Endpoint, "v1/traces"), content, ct);
        response.EnsureSuccessStatusCode();
    }

    private static CollectedSpan Span(string scope, string name, Dictionary<string, JsonNode>? attributes = null) =>
        new("test", "", scope, "11111111111111111111111111111111", Guid.NewGuid().ToString("N")[..16], "", name, "internal",
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, attributes ?? []);
}
