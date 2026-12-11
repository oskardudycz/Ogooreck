using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using Ogooreck.API;
using Ogooreck.Assertions;
using Ogooreck.Testing;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Telemetry;

public class DiagnosticsTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>, IDisposable
{
    private const string TestSourceName = "Ogooreck.Api.Tests.DiagnosticsTests";
    private static readonly ActivitySource TestSource = new(TestSourceName);

    private readonly Guid cartId = Guid.NewGuid();
    private readonly OgooreckSpans spans = new();

    [Fact]
    public async Task RunningATest_TracesGivenWhenThenWithEachCatchUpUnderItsStep()
    {
        await using var app = For<Program>();
        await app.Given().When(GetCart(Guid.NewGuid())).Then([ExpectError(NotFound)], TestContext.Current.CancellationToken);

        await app.Given(AddProduct(cartId, "socks"))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK)], TestContext.Current.CancellationToken);

        var run = RunOf($"When request GET /carts/{cartId}");
        Assert.Equal("Ogooreck Given/When/Then", run.DisplayName);
        Assert.Equal(["Given", $"When request GET /carts/{cartId}", "Then"], NamesUnder(run));
        Assert.Equal([$"Given step 1 request POST /carts/{cartId}/products"], NamesUnder(Named("Given", run)));
        Assert.Equal(["catch-up"], NamesUnder(Named($"Given step 1 request POST /carts/{cartId}/products", run)));
        Assert.Equal(["catch-up"], NamesUnder(Named($"When request GET /carts/{cartId}", run)));
        Assert.Equal(["expectation 1"], NamesUnder(Named("Then", run)));
        Assert.Equal(ActivityStatusCode.Unset, run.Status);
    }

    [Fact]
    public async Task RunningTheFirstTestOnAnApp_TracesItsStartInBefore()
    {
        await using var app = For<Program>().Use(new TracingPlugin());

        await app.Given().When(GetCart(cartId)).Then([ExpectError(NotFound)], TestContext.Current.CancellationToken);

        var run = RunOf($"When request GET /carts/{cartId}");
        Assert.Equal(["Before", $"When request GET /carts/{cartId}", "Then"], NamesUnder(run));
        Assert.Equal(["start app", "start plugin TracingPlugin"], NamesUnder(Named("Before", run)));
    }

    [Fact]
    public async Task TestThatFails_MarksItsRunAsAnErrorWithTheFailure()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], TestContext.Current.CancellationToken));

        var run = RunOf($"When request GET /carts/{cartId}");
        Assert.Equal(ActivityStatusCode.Error, run.Status);
        Assert.Equal(error.Message, run.StatusDescription);
    }

    [Fact]
    public async Task RunningATest_NamesItOnTheRun()
    {
        var whenLine = CurrentLine() + 1;
        await api.Given().When(GetCart(cartId)).Then([ExpectError(NotFound)], TestContext.Current.CancellationToken);

        var run = RunOf($"When request GET /carts/{cartId}");
        Assert.Equal($"{typeof(DiagnosticsTests).FullName}.{nameof(RunningATest_NamesItOnTheRun)}", run.GetTagItem("code.function.name"));
        Assert.Equal(CurrentFile(), run.GetTagItem("code.file.path"));
        Assert.Equal(whenLine, run.GetTagItem("code.line.number"));
    }

    [Fact]
    public async Task RunningATest_NamesItOnEverySpanOfTheRun()
    {
        await api.Given(AddProduct(cartId, "socks")).When(GetCart(cartId)).Then([ExpectResponse(OK)], TestContext.Current.CancellationToken);

        var run = RunOf($"When request GET /carts/{cartId}");
        var test = $"{typeof(DiagnosticsTests).FullName}.{nameof(RunningATest_NamesItOnEverySpanOfTheRun)}";
        Assert.All(spans.Stopped.Where(span => span.TraceId == run.TraceId),
            span => Assert.Equal(test, span.GetTagItem("test.case.name")));
    }

    [Fact]
    public async Task RunningATestThroughAHelper_NamesTheTestNotTheHelper()
    {
        await RunInHelper(cartId);

        var run = RunOf($"When request GET /carts/{cartId}");
        var test = $"{typeof(DiagnosticsTests).FullName}.{nameof(RunningATestThroughAHelper_NamesTheTestNotTheHelper)}";
        Assert.Equal(test, run.GetTagItem("test.case.name"));
    }

    [Fact]
    public async Task RunningOutsideATestContext_NamesTheCallingMethod()
    {
        var ct = TestContext.Current.CancellationToken;
        Task running;
        using (ExecutionContext.SuppressFlow())
            running = Task.Run(() => RunOutsideContext(cartId, ct), ct);
        await running;

        var run = RunOf($"When request GET /carts/{cartId}");
        Assert.Equal($"{typeof(DiagnosticsTests).FullName}.{nameof(RunOutsideContext)}", run.GetTagItem("test.case.name"));
    }

    private Task RunInHelper(Guid id) =>
        api.Given().When(GetCart(id)).Then([ExpectError(NotFound)], TestContext.Current.CancellationToken);

    private Task RunOutsideContext(Guid id, CancellationToken ct) =>
        api.Given().When(GetCart(id)).Then([ExpectError(NotFound)], ct);

    [Fact]
    public async Task RunningATestInsideItsOwnSpan_NestsTheRunUnderIt()
    {
        using var testSpans = new ActivityListener
        {
            ShouldListenTo = source => source.Name == TestSourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(testSpans);
        using var test = TestSource.StartActivity(nameof(RunningATestInsideItsOwnSpan_NestsTheRunUnderIt))!;

        await api.Given().When(GetCart(cartId)).Then([ExpectError(NotFound)], TestContext.Current.CancellationToken);

        var run = RunOf($"When request GET /carts/{cartId}");
        Assert.Equal(test.TraceId, run.TraceId);
        Assert.Equal(test.SpanId, run.ParentSpanId);
    }

    [Fact]
    public async Task RunningATestWithoutItsOwnSpan_StartsANewTrace()
    {
        await api.Given().When(GetCart(cartId)).Then([ExpectError(NotFound)], TestContext.Current.CancellationToken);

        Assert.Equal(default, RunOf($"When request GET /carts/{cartId}").ParentSpanId);
    }

    [Fact]
    public async Task TestThatFails_RecordsTheFailureAsAnExceptionEvent()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], TestContext.Current.CancellationToken));

        var exception = Assert.Single(RunOf($"When request GET /carts/{cartId}").Events);
        Assert.Equal("exception", exception.Name);
        Assert.Equal(typeof(AssertionException).FullName, exception.Tags.Single(tag => tag.Key == "exception.type").Value);
        Assert.Equal(error.Message, exception.Tags.Single(tag => tag.Key == "exception.message").Value);
        Assert.StartsWith($"{typeof(AssertionException).FullName}: {error.Message}",
            (string)exception.Tags.Single(tag => tag.Key == "exception.stacktrace").Value!);
    }

    [Fact]
    public async Task CatchUpAfterTheWhenStepThatFails_MarksTheRunAsAnError()
    {
        await using var spec = api.With(setup => setup.CatchUp(_ => throw new InvalidOperationException("stuck")));

        await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given().When(GetCart(cartId)).Then([], TestContext.Current.CancellationToken));

        Assert.Equal(ActivityStatusCode.Error, RunOf($"When request GET /carts/{cartId}").Status);
    }

    [Fact]
    public async Task CatchUpThatFails_MarksItsSpanAsAnErrorWithTheFailure()
    {
        await using var spec = api.With(setup => setup.CatchUp(_ => throw new InvalidOperationException("stuck")));

        await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given().When(GetCart(cartId)).Then([], TestContext.Current.CancellationToken));

        var catchUp = Named("catch-up", RunOf($"When request GET /carts/{cartId}"));
        Assert.Equal(ActivityStatusCode.Error, catchUp.Status);
        Assert.EndsWith("catch-up function 1 of 1 failed: stuck", catchUp.StatusDescription);
    }

    [Fact]
    public async Task HostThatDoesNotStartInTime_FailsTheRunAndItsStartSpan()
    {
        await using var app = For(() => new TaskCompletionSource<Uri>().Task)
            .Clock(new PassingClock())
            .StartTimeout(TimeSpan.FromMinutes(1));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            app.Given().When(GetCart(cartId)).Then([ExpectError(NotFound)], TestContext.Current.CancellationToken));

        Assert.Equal(
            "Starting the host did not finish within 00:01:00. Give the app more time with StartTimeout(...) if it starts slowly, or check what it waits for at startup.",
            error.Message);
        var start = spans.Stopped.Single(span => span.DisplayName == "start app" && span.StatusDescription == error.Message);
        Assert.Equal(ActivityStatusCode.Error, start.Status);
    }

    [Fact]
    public async Task PluginsOwnSpans_NestUnderItsStartAndItsCatchUp()
    {
        await using var app = For<Program>().Use(new TracingPlugin());

        await app.Given().When(GetCart(cartId)).Then([ExpectError(NotFound)], TestContext.Current.CancellationToken);

        var run = RunOf($"When request GET /carts/{cartId}");
        Assert.Equal(["tracing plugin started"], NamesUnder(Named("start plugin TracingPlugin", run)));
        Assert.Equal(["tracing plugin caught up"], NamesUnder(Named("catch-up", run)));
    }

    [Fact]
    public void RunningATest_PublishesItsDurationsAsHistograms()
    {
        var instruments = new ConcurrentBag<string>();
        using var meters = new MeterListener
        {
            InstrumentPublished = (instrument, _) =>
            {
                if (instrument.Meter.Name == "Ogooreck")
                    instruments.Add(instrument.Name);
            }
        };

        meters.Start();

        Assert.Equal(
            ["ogooreck.catch_up.duration", "ogooreck.expectation.duration", "ogooreck.run.duration", "ogooreck.start.duration", "ogooreck.step.duration"],
            instruments.Order());
    }

    [Fact]
    public async Task ReportingCatchUpProgress_EmitsWaitStateSpansWhenStateChanges()
    {
        await using var app = api.With(spec => spec.CatchUp(new ReportingCatchUp()));

        await app.Given()
            .When(GetCart(cartId))
            .Then([ExpectError(NotFound)], TestContext.Current.CancellationToken);

        var run = RunOf($"When request GET /carts/{cartId}");
        var catchUp = Named("catch-up", run);
        var waitStates = spans.Stopped
            .Where(span => span.ParentSpanId == catchUp.SpanId && span.DisplayName == "wait state")
            .OrderBy(span => span.StartTimeUtc)
            .Select(span => span.GetTagItem("ogooreck.wait.progress")?.ToString())
            .ToArray();
        Assert.Equal(
        [
            "first: 1 left.",
            "first: 1 left. second: 2 left.",
            "second: 2 left."
        ], waitStates);
    }

    private sealed class ReportingCatchUp: ICatchUp
    {
        public Task CatchUp(CatchUpContext context)
        {
            context.NotCaughtUp("first", "1 left");
            context.NotCaughtUp("first", "1 left");
            context.NotCaughtUp("second", "2 left");
            context.CaughtUp("first");
            context.CaughtUp("second");
            return Task.CompletedTask;
        }
    }

    public void Dispose() => spans.Dispose();

    private Activity RunOf(string whenStep)
    {
        var when = spans.Stopped.Single(span => span.DisplayName == whenStep);
        return spans.Stopped.Single(span => span.SpanId == when.ParentSpanId);
    }

    private static int CurrentLine([CallerLineNumber] int line = 0) => line;

    private static string CurrentFile([CallerFilePath] string path = "") => path;

    private Activity Named(string name, Activity run) =>
        spans.Stopped.Single(span => span.TraceId == run.TraceId && span.DisplayName == name);

    private string[] NamesUnder(Activity parent) =>
        spans.Stopped.Where(span => span.ParentSpanId == parent.SpanId)
            .OrderBy(span => span.StartTimeUtc)
            .Select(span => span.DisplayName)
            .ToArray();

    private sealed class TracingPlugin: ISpecificationPlugin
    {
        private static readonly ActivitySource Source = new("Ogooreck");

        public void Register(SpecificationPluginRegistration registration) =>
            registration
                .Starting(_ => Traced("tracing plugin started"))
                .CatchUp(_ => Traced("tracing plugin caught up"));

        private static Task Traced(string name)
        {
            using (Source.StartActivity(name))
                return Task.CompletedTask;
        }
    }

    private sealed class OgooreckSpans: IDisposable
    {
        private readonly ActivityListener listener;

        public OgooreckSpans()
        {
            listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == "Ogooreck",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = Stopped.Enqueue
            };
            ActivitySource.AddActivityListener(listener);
        }

        public ConcurrentQueue<Activity> Stopped { get; } = new();

        public void Dispose() => listener.Dispose();
    }
}
