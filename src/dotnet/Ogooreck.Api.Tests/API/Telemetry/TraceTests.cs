using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.Api.Tests.API.Messages.Fixtures;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Telemetry;

public class TraceTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    private const string PlaceOrderSpan = "POST /carts/{id}/orders";

    private readonly Guid cartId = Guid.NewGuid();

    [Fact]
    public Task ExpectTrace_MatchesTheSpanTreeOfTheWhenRequest() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(PlaceOrder(cartId))
            .Then([ExpectResponse(Created), ExpectTrace(Span(PlaceOrderSpan, Span("publish OrderPlaced")))],
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectTrace_WithAWrongChild_FailsAtOnceDescribingTheFinishedSpans()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(PlaceOrder(cartId))
                .Then([ExpectTrace(Span(PlaceOrderSpan, Span("publish OrderCancelled")))],
                    TestContext.Current.CancellationToken));

        Assert.StartsWith(
            $"When request POST /carts/{cartId}/orders: ExpectTrace(Span({PlaceOrderSpan}, Span(publish OrderCancelled))): No span 'publish OrderCancelled' below '{PlaceOrderSpan}'.",
            error.Message);
        Assert.Contains("Finished spans of the test:", error.Message);
        Assert.Contains($"  POST /carts/{{id}}/products (trace ", error.Message);
        Assert.Contains($"  {PlaceOrderSpan} (trace ", error.Message);
        Assert.Contains("  publish OrderPlaced (trace ", error.Message);
    }

    [Fact]
    public async Task ExpectTrace_MatchesSpanAttributes()
    {
        await api.Given(AddProduct(cartId, "socks"))
            .When(PlaceOrder(cartId))
            .Then([ExpectTrace(Span(PlaceOrderSpan, new Dictionary<string, string> { ["cart.id"] = cartId.ToString() }))],
                TestContext.Current.CancellationToken);

        var secondCartId = Guid.NewGuid();
        var otherCartId = Guid.NewGuid();
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(secondCartId, "socks"))
                .When(PlaceOrder(secondCartId))
                .Then([ExpectTrace(Span(PlaceOrderSpan, new Dictionary<string, string> { ["cart.id"] = otherCartId.ToString() }))],
                    TestContext.Current.CancellationToken));

        Assert.Contains(
            $"No span '{PlaceOrderSpan}' with attributes {{cart.id={otherCartId}}}, the spans of that name have [{{cart.closed=true, cart.id={secondCartId}, cart.total=7.5,",
            error.Message);
    }

    [Fact]
    public async Task ExpectTrace_IgnoresTheSpansOfAParallelTest()
    {
        var spec = api;
        var otherCartId = Guid.NewGuid();
        var expected = ExpectTrace(Span(PlaceOrderSpan, Span("publish OrderPlaced")));

        var otherTest = spec.Given(AddProduct(otherCartId, "socks"))
            .When(PlaceOrder(otherCartId))
            .Then([ExpectResponse(Created), expected], TestContext.Current.CancellationToken);
        var thisTest = spec.Given(AddProduct(cartId, "socks"), ConfirmCart(cartId))
            .When(PlaceOrder(cartId))
            .Then([ExpectError(Conflict), expected], TestContext.Current.CancellationToken);

        await otherTest;
        var error = await Assert.ThrowsAsync<AssertionException>(() => thisTest);
        Assert.Contains($"When request POST /carts/{cartId}/orders: ExpectTrace(", error.Message);
        Assert.Contains($"No span 'publish OrderPlaced' below '{PlaceOrderSpan}'", error.Message);
    }

    [Fact]
    public async Task ExpectTrace_WaitsForASpanThatFinishesAfterTheResponse()
    {
        OrderHandling.Hold(cartId);
        await using var spec = api.With(setup => setup.CatchUp(_ =>
        {
            OrderHandling.Release(cartId);
            return Task.CompletedTask;
        }));

        await spec.Given(AddProduct(cartId, "socks"))
            .When(PlaceOrder(cartId))
            .Then([
                ExpectResponse(Created),
                ExpectTrace(Span(PlaceOrderSpan, Span("publish OrderPlaced", Span("handle OrderPlaced"))))
            ], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AttributeValues_AreStringsLikeJavaStringValueOf_UnderPlPlCulture()
    {
        var (culture, defaultCulture) = (CultureInfo.CurrentCulture, CultureInfo.DefaultThreadCurrentCulture);
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
        try
        {
            var spec = api;
            await spec.Given(AddProduct(cartId, "socks"), AddProduct(cartId, "shoes"))
                .When(PlaceOrder(cartId))
                .Then([ExpectTrace(Span(PlaceOrderSpan,
                        new Dictionary<string, string> { ["cart.closed"] = "true", ["cart.total"] = "57.4" }))],
                    TestContext.Current.CancellationToken);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = defaultCulture;
        }
    }

    [Fact]
    public async Task ExpectTrace_MatchesSiblingsAndSpansFurtherBelow()
    {
        await api.Given(AddProduct(cartId, "socks"))
            .When(PlaceOrder(cartId))
            .Then([ExpectTrace(Span(PlaceOrderSpan, Span("publish OrderPlaced"), Span("handle OrderPlaced")))],
                TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("missing", "No span 'missing'")]
    [InlineData("wrongAttributes", "No span 'POST /carts/{id}/orders' with attributes {cart.id=other}, the spans of that name have [{cart.closed=true,")]
    [InlineData("childNotBelow", "No span 'POST /carts/{id}/orders' below 'publish OrderPlaced'")]
    [InlineData("childWithWrongAttributes", "No span 'publish OrderPlaced' with attributes {messaging.message.id=other} below 'POST /carts/{id}/orders', the spans of that name have [{messaging.message.correlation_id=")]
    [InlineData("mismatchDeeperDown", "No span 'POST /carts/{id}/orders' below 'publish OrderPlaced'")]
    public async Task ExpectTrace_FailsWithTheFirstRuleTheTreeBreaks(string tree, string mismatch)
    {
        var expected = tree switch
        {
            "missing" => Span("missing"),
            "wrongAttributes" => Span(PlaceOrderSpan, new Dictionary<string, string> { ["cart.id"] = "other" }),
            "childNotBelow" => Span("publish OrderPlaced", Span(PlaceOrderSpan)),
            "childWithWrongAttributes" => Span(PlaceOrderSpan,
                Span("publish OrderPlaced", new Dictionary<string, string> { ["messaging.message.id"] = "other" })),
            _ => Span(PlaceOrderSpan, Span("publish OrderPlaced", Span(PlaceOrderSpan)))
        };

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(PlaceOrder(cartId))
                .Then([ExpectTrace(expected)], TestContext.Current.CancellationToken));

        Assert.Contains($"ExpectTrace({expected}): {mismatch}", error.Message);
    }

    [Fact]
    public async Task ExpectTrace_WithNoSpansOfTheTest_FailsListingNone()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given()
                .When(Action(_ => Task.CompletedTask))
                .Then([ExpectTrace(Span("never"))], TestContext.Current.CancellationToken));

        Assert.Equal(
            $"When action: ExpectTrace(Span(never)): No span 'never'.{Environment.NewLine}Finished spans of the test:{Environment.NewLine}  Ogooreck action (trace ",
            error.Message[..error.Message.IndexOf("(trace ", StringComparison.Ordinal)] + "(trace ");
    }

    [Fact]
    public async Task CancellingThen_WhileExpectTraceWaits_NamesTheExpectation()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(500));
        await using var telemetry = new OwnSource();
        await using var spec = api.With(setup => setup.Telemetry(telemetry));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            spec.Given()
                .When(GetCart(cartId))
                .Then([ExpectTrace(Span("never"))], cancellation.Token));

        Assert.Equal(
            $"Then was cancelled while ExpectTrace(Span(never)) was waiting, after the When request GET /carts/{cartId}.",
            error.Message);
    }

    [Fact]
    public async Task SpansOfGivenSteps_CountForExpectTrace()
    {
        await api.Given(AddProduct(cartId, "socks"), PlaceOrder(cartId))
            .When(GetCart(cartId))
            .Then([ExpectTrace(Span(PlaceOrderSpan, Span("publish OrderPlaced")))], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectTrace_OnASpanThatEndsAfterTheStep_PassesOnceItEnds()
    {
        var ending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var spec = api.With(setup => setup.CatchUp(_ =>
        {
            ending.TrySetResult();
            return Task.CompletedTask;
        }));

        await spec.Given()
            .When(Action(context =>
            {
                var work = StartOpen("late work", context.Traceparent);
                _ = ending.Task.ContinueWith(_ => work.Stop(), TaskScheduler.Default);
                return Task.CompletedTask;
            }))
            .Then([ExpectTrace(Span("late work"))], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SpansOfAGivenStepStillOpen_AreWaitedForBeforeExpectTrace()
    {
        Activity? work = null;
        var catchUps = 0;
        await using var spec = api.With(setup => setup.CatchUp(_ =>
        {
            if (Interlocked.Increment(ref catchUps) == 2)
                work!.Stop();
            return Task.CompletedTask;
        }));

        await spec.Given(Action(context =>
            {
                work = StartOpen("given work", context.Traceparent);
                return Task.CompletedTask;
            }))
            .When(Action(_ => Task.CompletedTask))
            .Then([ExpectTrace(Span("given work"))], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ASpanOfTheStepThatNeverEnds_FailsAtTheDeadline_NamingIt()
    {
        var clock = new FakeTimeProvider();
        using var work = new ActivityHolder();
        await using var spec = api.With(setup => setup.Clock(clock).Deadline(TimeSpan.FromSeconds(2)).CatchUp(_ =>
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            return Task.CompletedTask;
        }));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given()
                .When(Action(context =>
                {
                    work.Add(StartOpen("never ending", context.Traceparent));
                    return Task.CompletedTask;
                }))
                .Then([ExpectTrace(Span("never ending"))], TestContext.Current.CancellationToken));

        Assert.Equal("When action: the app didn't catch up within 00:00:02. spans of the When action: 1 open: never ending.", error.Message);
    }

    [Fact]
    public async Task TwoSpansOpen_AreBothNamed()
    {
        var clock = new FakeTimeProvider();
        using var work = new ActivityHolder();
        await using var spec = api.With(setup => setup.Clock(clock).Deadline(TimeSpan.FromSeconds(2)).CatchUp(_ =>
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            return Task.CompletedTask;
        }));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given()
                .When(Action(context =>
                {
                    work.Add(StartOpen("first open", context.Traceparent));
                    work.Add(StartOpen("second open", context.Traceparent));
                    return Task.CompletedTask;
                }))
                .Then([ExpectTrace(Span("first open"))], TestContext.Current.CancellationToken));

        Assert.EndsWith(" spans of the When action: 2 open: first open, second open.", error.Message);
    }

    [Fact]
    public async Task ASpanThatNeverEnds_WithoutExpectTrace_DoesNotHoldTheStep()
    {
        using var work = new ActivityHolder();

        await api.Given()
            .When(Action(context =>
            {
                work.Add(StartOpen("never ending", context.Traceparent));
                return Task.CompletedTask;
            }))
            .Then([], TestContext.Current.CancellationToken);
    }

    private static readonly ActivitySource Work = new("Ogooreck.Api.Tests.Work");

    private static Activity StartOpen(string name, string traceparent)
    {
        var previous = Activity.Current;
        var activity = Work.StartActivity(name, ActivityKind.Internal, traceparent)!;
        Activity.Current = previous;
        return activity;
    }

    private sealed class ActivityHolder: IDisposable
    {
        private readonly List<Activity> activities = [];

        public void Add(Activity activity) => activities.Add(activity);

        public void Dispose()
        {
            foreach (var activity in activities)
                activity.Stop();
        }
    }

    private sealed class OwnSource: ITelemetrySource
    {
        private readonly ITelemetrySource inProcess = TelemetrySources.InProcess();

        public void Attach(Recorded<RecordedSpan> spans, Recorded<RecordedMeasurement> measurements) =>
            inProcess.Attach(spans, measurements);

        public Task Collect(CancellationToken ct) => inProcess.Collect(ct);

        public ValueTask DisposeAsync() => inProcess.DisposeAsync();
    }
}
