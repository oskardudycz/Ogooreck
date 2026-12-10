using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.Api.Tests.API.Messages.Fixtures;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.API.Telemetry.TestSpans;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Telemetry;

public class TraceTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    private const string CheckOutSpan = "POST /carts/{id}/checkout";

    private readonly Guid cartId = Guid.NewGuid();

    [Fact]
    public Task ExpectingTheSpanTreeOfACheckout_Passes() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([ExpectResponse(Created), ExpectTrace(Span(CheckOutSpan, Span("publish OrderPlaced")))],
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingASpanTheAppNeverStarted_FailsAtOnceListingTheFinishedSpans()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(CheckOut(cartId))
                .Then([ExpectTrace(Span(CheckOutSpan, Span("publish OrderCancelled")))],
                    TestContext.Current.CancellationToken));

        Assert.StartsWith(
            $"Given:{Environment.NewLine}  1. request POST /carts/{cartId}/products{Environment.NewLine}When request POST /carts/{cartId}/checkout: ExpectTrace(Span({CheckOutSpan}, Span(publish OrderCancelled))): No span 'publish OrderCancelled' below '{CheckOutSpan}'.",
            error.Message);
        Assert.Contains("Finished spans of the test:", error.Message);
        Assert.Contains($"  POST /carts/{{id}}/products (trace ", error.Message);
        Assert.Contains($"  {CheckOutSpan} (trace ", error.Message);
        Assert.Contains("  publish OrderPlaced (trace ", error.Message);
    }

    [Fact]
    public async Task ExpectingSpanAttributes_Passes()
    {
        await api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([ExpectTrace(Span(CheckOutSpan, new Dictionary<string, string> { ["cart.id"] = cartId.ToString() }))],
                TestContext.Current.CancellationToken);

        var secondCartId = Guid.NewGuid();
        var otherCartId = Guid.NewGuid();
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(secondCartId, "socks"))
                .When(CheckOut(secondCartId))
                .Then([ExpectTrace(Span(CheckOutSpan, new Dictionary<string, string> { ["cart.id"] = otherCartId.ToString() }))],
                    TestContext.Current.CancellationToken));

        Assert.Contains(
            $"No span '{CheckOutSpan}' with attributes {{cart.id={otherCartId}}}, the spans of that name have [{{cart.closed=true, cart.id={secondCartId}, cart.total=7.5,",
            error.Message);
    }

    [Fact]
    public async Task ExpectingATraceAlongsideAnotherTest_LeavesItsSpansOut()
    {
        var spec = api;
        var otherCartId = Guid.NewGuid();
        var expected = ExpectTrace(Span(CheckOutSpan, Span("publish OrderPlaced")));

        var otherTest = spec.Given(AddProduct(otherCartId, "socks"))
            .When(CheckOut(otherCartId))
            .Then([ExpectResponse(Created), expected], TestContext.Current.CancellationToken);
        var thisTest = spec.Given()
            .When(CheckOut(cartId))
            .Then([ExpectError(NotFound), expected], TestContext.Current.CancellationToken);

        await otherTest;
        var error = await Assert.ThrowsAsync<AssertionException>(() => thisTest);
        Assert.Contains($"When request POST /carts/{cartId}/checkout: ExpectTrace(", error.Message);
        Assert.Contains($"No span 'publish OrderPlaced' below '{CheckOutSpan}'", error.Message);
    }

    [Fact]
    public async Task ExpectingASpanThatEndsAfterTheResponse_WaitsForIt()
    {
        OrderHandling.Hold(cartId);
        await using var spec = api.With(setup => setup.CatchUp(_ =>
        {
            OrderHandling.Release(cartId);
            return Task.CompletedTask;
        }));

        await spec.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([
                ExpectResponse(Created),
                ExpectTrace(Span(CheckOutSpan, Span("publish OrderPlaced", Span("handle OrderPlaced"))))
            ], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingAttributesUnderAPolishCulture_ComparesThemLikeJavaStringValueOf()
    {
        var (culture, defaultCulture) = (CultureInfo.CurrentCulture, CultureInfo.DefaultThreadCurrentCulture);
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
        try
        {
            var spec = api;
            await spec.Given(AddProduct(cartId, "socks"), AddProduct(cartId, "shoes"))
                .When(CheckOut(cartId))
                .Then([ExpectTrace(Span(CheckOutSpan,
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
    public async Task ExpectingSiblingsAndDeeperSpans_Passes()
    {
        await api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([ExpectTrace(Span(CheckOutSpan, Span("publish OrderPlaced"), Span("handle OrderPlaced")))],
                TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("missing", "No span 'missing'")]
    [InlineData("wrongAttributes", "No span 'POST /carts/{id}/checkout' with attributes {cart.id=other}, the spans of that name have [{cart.closed=true,")]
    [InlineData("childNotBelow", "No span 'POST /carts/{id}/checkout' below 'publish OrderPlaced'")]
    [InlineData("childWithWrongAttributes", "No span 'publish OrderPlaced' with attributes {messaging.message.id=other} below 'POST /carts/{id}/checkout', the spans of that name have [{messaging.message.correlation_id=")]
    [InlineData("mismatchDeeperDown", "No span 'POST /carts/{id}/checkout' below 'publish OrderPlaced'")]
    public async Task ExpectingATreeThatBreaksSeveralRules_FailsNamingTheFirst(string tree, string mismatch)
    {
        var expected = tree switch
        {
            "missing" => Span("missing"),
            "wrongAttributes" => Span(CheckOutSpan, new Dictionary<string, string> { ["cart.id"] = "other" }),
            "childNotBelow" => Span("publish OrderPlaced", Span(CheckOutSpan)),
            "childWithWrongAttributes" => Span(CheckOutSpan,
                Span("publish OrderPlaced", new Dictionary<string, string> { ["messaging.message.id"] = "other" })),
            _ => Span(CheckOutSpan, Span("publish OrderPlaced", Span(CheckOutSpan)))
        };

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(CheckOut(cartId))
                .Then([ExpectTrace(expected)], TestContext.Current.CancellationToken));

        Assert.Contains($"ExpectTrace({expected}): {mismatch}", error.Message);
    }

    [Fact]
    public async Task ExpectingATraceWhenTheTestHasNoSpans_FailsListingNone()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given()
                .When(Action(_ => Task.CompletedTask))
                .Then([ExpectTrace(Span("never"))], TestContext.Current.CancellationToken));

        Assert.Equal(
            $"When action: ExpectTrace(Span(never)): No span 'never'.{Environment.NewLine}  Finished spans of the test:{Environment.NewLine}    Ogooreck action (trace ",
            error.Message[..error.Message.IndexOf("(trace ", StringComparison.Ordinal)] + "(trace ");
    }

    [Fact]
    public async Task CancellingWhileWaitingForATrace_NamesTheExpectation()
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
    public async Task ExpectingASpanOfAGivenStep_Passes()
    {
        await api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(GetCart(cartId))
            .Then([ExpectTrace(Span(CheckOutSpan, Span("publish OrderPlaced")))], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingSpansOfWorkThatContinuesAnEarlierTraceWithALink_FindsThem()
    {
        var earlier = $"00-{ActivityTraceId.CreateRandom()}-{ActivitySpanId.CreateRandom()}-01";

        await api.Given()
            .When(Action(_ =>
            {
                ContinueWithALink(earlier, "handle payment timeout", "append");
                return Task.CompletedTask;
            }))
            .Then([ExpectTrace(Span("handle payment timeout", Span("append")))], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingSpansOfWorkThatContinuesAnEarlierTraceFromOtherContinuedWork_FindsThem()
    {
        var earlier = $"00-{ActivityTraceId.CreateRandom()}-{ActivitySpanId.CreateRandom()}-01";

        await api.Given()
            .When(Action(_ =>
            {
                ContinueFromContinuedWork(earlier, "close cart", "append");
                return Task.CompletedTask;
            }))
            .Then([ExpectTrace(Span("close cart", Span("append")))], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingASpanOfTheEarlierTraceThatContinuedWorkTakesOver_LeavesItOut()
    {
        var earlier = Finished("earlier checkout");

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given()
                .When(Action(_ =>
                {
                    ContinueFromContinuedWork(earlier, "close cart", "append");
                    return Task.CompletedTask;
                }))
                .Then([ExpectTrace(Span("earlier checkout"))], TestContext.Current.CancellationToken));

        Assert.Contains("No span 'earlier checkout'", error.Message);
        Assert.Contains("  close cart (trace ", error.Message);
    }

    [Fact]
    public async Task ExpectingASpanThatEndsAfterTheStep_PassesOnceItEnds()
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
    public async Task ExpectingASpanOfContinuedWorkThatEndsAfterTheStep_PassesOnceItEnds()
    {
        var earlier = $"00-{ActivityTraceId.CreateRandom()}-{ActivitySpanId.CreateRandom()}-01";
        var ending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var spec = api.With(setup => setup.CatchUp(_ =>
        {
            ending.TrySetResult();
            return Task.CompletedTask;
        }));

        await spec.Given()
            .When(Action(context =>
            {
                var work = StartOpenWithALink("late timeout handling", earlier);
                _ = ending.Task.ContinueWith(_ => work.Stop(), TaskScheduler.Default);
                return Task.CompletedTask;
            }))
            .Then([ExpectTrace(Span("late timeout handling"))], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingASpanOfWorkThatContinuesAnEarlierTraceFromOtherContinuedWorkAndEndsAfterTheStep_PassesOnceItEnds()
    {
        var earlier = $"00-{ActivityTraceId.CreateRandom()}-{ActivitySpanId.CreateRandom()}-01";
        var ending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var spec = api.With(setup => setup.CatchUp(_ =>
        {
            ending.TrySetResult();
            return Task.CompletedTask;
        }));

        await spec.Given()
            .When(Action(context =>
            {
                var work = StartOpenFromContinuedWork("late cart closing", earlier);
                _ = ending.Task.ContinueWith(_ => work.Stop(), TaskScheduler.Default);
                return Task.CompletedTask;
            }))
            .Then([ExpectTrace(Span("late cart closing"))], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingATraceWhileAGivenStepsSpanIsOpen_WaitsForIt()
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
    public async Task ExpectingATraceWhileASpanNeverEnds_FailsAtTheDeadlineNamingIt()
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
    public async Task ExpectingATraceWhileTwoSpansNeverEnd_FailsNamingBoth()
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
    public async Task SpanThatNeverEndsWithoutATraceExpectation_DoesNotHoldTheStep()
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

    private sealed class OwnSource: ITelemetrySource
    {
        private readonly ITelemetrySource inProcess = TelemetrySources.InProcess();

        public void Attach(Recorded<RecordedSpan> spans, Recorded<RecordedMeasurement> measurements) =>
            inProcess.Attach(spans, measurements);

        public Task Collect(CancellationToken ct) => inProcess.Collect(ct);

        public ValueTask DisposeAsync() => inProcess.DisposeAsync();
    }
}
