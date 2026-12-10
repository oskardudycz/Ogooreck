using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Telemetry;

public class MetricTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    private static readonly Dictionary<string, string> Web = new() { ["channel"] = "web" };

    private readonly Guid cartId = Guid.NewGuid();

    [Fact]
    public Task CheckingOut_CountsTheOrder() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([ExpectResponse(Created), ExpectMetric("orders.placed", Web, 1)], TestContext.Current.CancellationToken);

    [Fact]
    public async Task CheckingOutAlongsideAnotherTest_CountsOnlyThisTestsOrder()
    {
        var otherCartId = Guid.NewGuid();
        using var bothPlaced = new CountdownEvent(2);
        TestStep CheckOutAlongsideTheOtherTest(Guid id) =>
            Request(async client =>
            {
                var response = await client.PostAsync($"/carts/{id}/checkout", null, TestContext.Current.CancellationToken);
                bothPlaced.Signal();
                bothPlaced.Wait(TestContext.Current.CancellationToken);
                return response;
            });

        await Task.WhenAll(
            Task.Run(() => api.Given(AddProduct(cartId, "socks"))
                .When(CheckOutAlongsideTheOtherTest(cartId))
                .Then([ExpectMetric("orders.placed", Web, 1)], TestContext.Current.CancellationToken), TestContext.Current.CancellationToken),
            Task.Run(() => api.Given(AddProduct(otherCartId, "socks"))
                .When(CheckOutAlongsideTheOtherTest(otherCartId))
                .Then([ExpectMetric("orders.placed", Web, 1)], TestContext.Current.CancellationToken), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExpectingASmallerIncreaseThanTheAppRecorded_FailsAtOnce()
    {
        var otherCartId = Guid.NewGuid();
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"), AddProduct(otherCartId, "socks"))
                .When(CheckOutBoth(cartId, otherCartId))
                .Then([ExpectMetric("orders.placed", Web, 1)], TestContext.Current.CancellationToken));

        Assert.Equal(
            $"Given:{Environment.NewLine}  1. request POST /carts/{cartId}/products{Environment.NewLine}  2. request POST /carts/{otherCartId}/products{Environment.NewLine}When request POST /carts/{otherCartId}/checkout: ExpectMetric(orders.placed, {{channel=web}}, 1): expected an increase of 1 since the baseline, but found 2.",
            error.Message);
    }

    [Fact]
    public Task ExpectingAMetricBySomeTags_SumsEverySeriesThatHasThem()
    {
        var otherCartId = Guid.NewGuid();
        return api.Given(AddProduct(cartId, "socks"), AddProduct(otherCartId, "socks"))
            .When(CheckOutBoth(cartId, otherCartId))
            .Then([
                ExpectMetric("orders.placed", Web, 2),
                ExpectMetric("orders.placed", new Dictionary<string, string> { ["channel"] = "web", ["cart.id"] = cartId.ToString() }, 1)
            ], TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task ExpectingAMetricWithNoBaseline_CountsFromZero() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([ExpectMetric("orders.placed", new Dictionary<string, string> { ["cart.id"] = cartId.ToString() }, 1)],
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingAHistogram_CountsItsMeasurementsNotTheirSum()
    {
        var route = new Dictionary<string, string> { ["http.route"] = "/carts/{id}/checkout" };
        await api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([ExpectMetric("http.server.request.duration", route, 1)], TestContext.Current.CancellationToken);

        var otherCartId = Guid.NewGuid();
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(otherCartId, "socks"))
                .When(CheckOut(otherCartId))
                .Then([ExpectMetric("http.server.request.duration", route, 0.034)], TestContext.Current.CancellationToken));

        Assert.Contains("expected an increase of 0.034 since the baseline, but found 1.", error.Message);
    }

    [Fact]
    public async Task ExpectingAMeasurementWithoutATraceId_CountsItByTags()
    {
        await using var spec = api.With(setup => setup.Use(new CartExpiriesHandled()));

        await spec.Given()
            .When(ExpireCart(cartId))
            .Then([
                ExpectResponse(Accepted),
                ExpectMetric("carts.expired", new Dictionary<string, string> { ["cart.id"] = cartId.ToString() }, 1)
            ], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingAMeasurementInsideASpanThatEndsAfterTheStep_CountsIt()
    {
        var ending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tags = new Dictionary<string, string> { ["work.id"] = cartId.ToString() };
        await using var spec = api.With(setup => setup.CatchUp(_ =>
        {
            ending.TrySetResult();
            return Task.CompletedTask;
        }));

        await spec.Given()
            .When(Action(context =>
            {
                var previous = Activity.Current;
                var work = Work.StartActivity("work", ActivityKind.Internal, context.Traceparent)!;
                WorkDone.Add(1, new KeyValuePair<string, object?>("work.id", cartId.ToString()));
                Activity.Current = previous;
                _ = ending.Task.ContinueWith(_ => work.Stop(), TaskScheduler.Default);
                return Task.CompletedTask;
            }))
            .Then([ExpectMetric("work.done", tags, 1)], TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task ExpectingAMeasurementOfWorkThatStartsItsOwnTraceLinkedToTheStep_CountsIt() =>
        api.Given()
            .When(Action(context =>
            {
                DoWorkInItsOwnTrace(linkedTo: context.Traceparent);
                return Task.CompletedTask;
            }))
            .Then([ExpectMetric("work.done", new Dictionary<string, string> { ["work.id"] = cartId.ToString() }, 1)],
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingAMeasurementOfWorkInItsOwnTraceLinkedToTheStepThatEndsAfterTheStep_CountsIt()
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
                var previous = Activity.Current;
                Activity.Current = null;
                var work = Work.StartActivity("work", ActivityKind.Internal, default(ActivityContext),
                    links: [new ActivityLink(ActivityContext.Parse(context.Traceparent, null))])!;
                WorkDone.Add(1, new KeyValuePair<string, object?>("work.id", cartId.ToString()));
                Activity.Current = previous;
                _ = ending.Task.ContinueWith(_ => work.Stop(), TaskScheduler.Default);
                return Task.CompletedTask;
            }))
            .Then([ExpectMetric("work.done", new Dictionary<string, string> { ["work.id"] = cartId.ToString() }, 1)],
                TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task ExpectingAMeasurementOfWorkInItsOwnTraceNotLinkedToTheStep_LeavesItOut() =>
        api.Given()
            .When(Action(_ =>
            {
                DoWorkInItsOwnTrace(linkedTo: null);
                return Task.CompletedTask;
            }))
            .Then([ExpectMetric("work.done", new Dictionary<string, string> { ["work.id"] = cartId.ToString() }, 0)],
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingAMetricByTagsNoSeriesHas_FailsAtOnceWithIncreaseZero()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(CheckOut(cartId))
                .Then([ExpectMetric("orders.placed", new Dictionary<string, string> { ["channel"] = "phone" }, 1)],
                    TestContext.Current.CancellationToken));

        Assert.Equal(
            $"Given:{Environment.NewLine}  1. request POST /carts/{cartId}/products{Environment.NewLine}When request POST /carts/{cartId}/checkout: ExpectMetric(orders.placed, {{channel=phone}}, 1): expected an increase of 1 since the baseline, but found 0.",
            error.Message);
    }

    [Fact]
    public async Task CancellingWhileWaitingForAMetric_NamesTheExpectation()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await using var telemetry = new CancellingAtTheFirstCheck(cancellation);
        await using var spec = api.With(setup => setup.Telemetry(telemetry));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            spec.Given()
                .When(GetCart(cartId))
                .Then([ExpectMetric("orders.placed", new Dictionary<string, string> { ["cart.id"] = cartId.ToString() }, 1)],
                    cancellation.Token));

        Assert.Equal(
            $"Then was cancelled while ExpectMetric(orders.placed, {{cart.id={cartId}}}, 1) was waiting, after the When request GET /carts/{cartId}.",
            error.Message);
    }

    private static readonly ActivitySource Work = new("Ogooreck.Api.Tests.Work");

    private static readonly Counter<int> WorkDone = new Meter("Ogooreck.Api.Tests.Work").CreateCounter<int>("work.done");

    private void DoWorkInItsOwnTrace(string? linkedTo)
    {
        var previous = Activity.Current;
        Activity.Current = null;
        using (Work.StartActivity("work", ActivityKind.Internal, default(ActivityContext),
                   links: linkedTo is null ? null : [new ActivityLink(ActivityContext.Parse(linkedTo, null))]))
            WorkDone.Add(1, new KeyValuePair<string, object?>("work.id", cartId.ToString()));
        Activity.Current = previous;
    }

    private sealed class CartExpiriesHandled: ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.CatchUp(ct => registration.AppServices.GetRequiredService<CartExpiries>().AllHandled(ct));
    }

    private static TestStep CheckOutBoth(Guid first, Guid second) =>
        Request(async client =>
        {
            await client.PostAsync($"/carts/{first}/checkout", null, TestContext.Current.CancellationToken);
            return await client.PostAsync($"/carts/{second}/checkout", null, TestContext.Current.CancellationToken);
        });

    private sealed class CancellingAtTheFirstCheck(CancellationTokenSource cancellation): ITelemetrySource
    {
        private readonly ITelemetrySource inProcess = TelemetrySources.InProcess();
        private int collects;

        public void Attach(Recorded<RecordedSpan> spans, Recorded<RecordedMeasurement> measurements) =>
            inProcess.Attach(spans, measurements);

        public async Task Collect(CancellationToken ct)
        {
            await inProcess.Collect(ct);
            if (Interlocked.Increment(ref collects) == 2)
                await cancellation.CancelAsync();
        }

        public ValueTask DisposeAsync() => inProcess.DisposeAsync();
    }
}
