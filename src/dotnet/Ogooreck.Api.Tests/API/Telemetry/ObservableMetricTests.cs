using System.Diagnostics.Metrics;
using Ogooreck.Api.Tests.API.Telemetry.Fixtures;
using Ogooreck.Assertions;
using Ogooreck.Testing;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Telemetry;

[Collection(nameof(SerialMetrics))]
public class ObservableMetricTests
{
    private static readonly Dictionary<string, string> AnyTags = new();

    [Fact]
    public async Task ExpectingAnObservableCounter_UsesItsCumulativeValues()
    {
        await using var spec = For<Program>();
        await spec.Given(FiveOpenCarts())
            .When(OpenTwoCarts())
            .Then([ExpectMetric("carts.open", AnyTags, 2)], TestContext.Current.CancellationToken);

        await using var other = For<Program>();
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            other.Given(FiveOpenCarts())
                .When(OpenTwoCarts())
                .Then([ExpectMetric("carts.open", AnyTags, 7)], TestContext.Current.CancellationToken));

        Assert.Equal(
            $"Given:{Environment.NewLine}  1. request POST /carts{Environment.NewLine}  2. request POST /carts{Environment.NewLine}  3. request POST /carts{Environment.NewLine}  4. request POST /carts{Environment.NewLine}  5. request POST /carts{Environment.NewLine}When request POST /carts: ExpectMetric(carts.open, {{}}, 7): expected an increase of 7 since the baseline, but found 2.",
            error.Message);
    }

    [Fact]
    public async Task ExpectingAnObservableCounterOfTwoLiveHosts_SumsBothWhicheverIsReadFirst()
    {
        await using var older = For<Program>().Deadline(TimeSpan.FromSeconds(2));
        await using var younger = For<Program>().Deadline(TimeSpan.FromSeconds(2));
        await older.Given(CreateCart()).When(CreateCart()).Then([ExpectResponse(Created)], TestContext.Current.CancellationToken);
        await younger.Given(CreateCart()).When(CreateCart()).Then([ExpectResponse(Created)], TestContext.Current.CancellationToken);

        await older.Given(FiveOpenCarts()).When(OpenTwoCarts())
            .Then([ExpectMetric("carts.open", AnyTags, 2)], TestContext.Current.CancellationToken);
        await younger.Given(FiveOpenCarts()).When(OpenTwoCarts())
            .Then([ExpectMetric("carts.open", AnyTags, 2)], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingACumulativeSeriesWithNoBaseline_CountsFromZero()
    {
        var cartId = Guid.NewGuid();
        var name = $"carts.pending.{cartId:N}";
        var pending = new Dictionary<string, int>();
        using var meter = new Meter($"Ogooreck.Api.Tests.{cartId:N}");
        meter.CreateObservableGauge(name, () =>
            pending.Select(each => new Measurement<int>(each.Value, new KeyValuePair<string, object?>("cart.id", each.Key))).ToList());
        await using var spec = For<Program>();

        await spec.Given()
            .When(Action(_ =>
            {
                pending[cartId.ToString()] = 4;
                return Task.CompletedTask;
            }))
            .Then([ExpectMetric(name, new Dictionary<string, string> { ["cart.id"] = cartId.ToString() }, 4)],
                TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingAGaugeAfterGivenSteps_ChecksItsCurrentValue()
    {
        var cartId = Guid.NewGuid();
        var name = $"orders.in_progress.{cartId:N}";
        var inProgress = 0;
        using var meter = new Meter($"Ogooreck.Api.Tests.Gauge.{cartId:N}");
        meter.CreateObservableGauge(name, () =>
            new Measurement<int>(inProgress, new KeyValuePair<string, object?>("cart.id", cartId.ToString())));
        await using var spec = For<Program>();

        await spec.Given(Action(_ =>
            {
                inProgress = 2;
                return Task.CompletedTask;
            }))
            .When(GetCart(cartId))
            .Then([ExpectGauge(name, new Dictionary<string, string> { ["cart.id"] = cartId.ToString() }, 2)],
                TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectingAGaugeWithAnotherValue_FailsSayingWhatWasFound()
    {
        var cartId = Guid.NewGuid();
        var name = $"orders.in_progress.{cartId:N}";
        using var meter = new Meter($"Ogooreck.Api.Tests.Gauge.{cartId:N}");
        meter.CreateObservableGauge(name, () =>
            new Measurement<int>(1, new KeyValuePair<string, object?>("cart.id", cartId.ToString())));
        await using var spec = For<Program>();

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given()
                .When(GetCart(cartId))
                .Then([ExpectGauge(name, new Dictionary<string, string> { ["cart.id"] = cartId.ToString() }, 2)],
                    TestContext.Current.CancellationToken));

        Assert.Contains($"ExpectGauge({name}, {{cart.id={cartId}}}, 2): expected value 2, but found 1.", error.Message);
    }

    [Fact]
    public async Task ExpectingAGaugeThatWasNeverRecorded_FailsSayingNoneWasFound()
    {
        await using var spec = For<Program>();

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given()
                .When(GetCart(cartId: Guid.NewGuid()))
                .Then([ExpectGauge("orders.missing", AnyTags, 1)], TestContext.Current.CancellationToken));

        Assert.Contains("ExpectGauge(orders.missing, {}, 1): expected value 1, but found none.", error.Message);
    }

    private static Ogooreck.API.TestStep[] FiveOpenCarts() =>
        [CreateCart(), CreateCart(), CreateCart(), CreateCart(), CreateCart()];

    private static Ogooreck.API.TestStep OpenTwoCarts() =>
        Request(async client =>
        {
            await client.PostAsync("/carts", null, TestContext.Current.CancellationToken);
            return await client.PostAsync("/carts", null, TestContext.Current.CancellationToken);
        });
}
