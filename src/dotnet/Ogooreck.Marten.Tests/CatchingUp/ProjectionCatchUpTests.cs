using System.Collections.Concurrent;
using System.Diagnostics;
using JasperFx.Events.Projections;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.Assertions;
using Ogooreck.Marten.Tests.Fixtures;
using Ogooreck.Sample.Marten.Carts.GettingCart;
using Ogooreck.Sample.Marten.Events;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Marten.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Marten.Tests.CatchingUp;

public class ProjectionCatchUpTests(PostgresDatabase database): IDisposable
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider clock = new();
    private readonly ManualResetEventSlim release = new();
    private readonly ConcurrentQueue<Activity> stopped = new();
    private ActivityListener? listener;

    public void Dispose()
    {
        release.Set();
        listener?.Dispose();
    }

    private string Json => $"{{\"cartId\":\"{cartId}\"}}";

    private MartenApi WithHeldProjection(MartenPlugin? plugin = null) =>
        MartenApi.WithProjections(database,
            options => options.Projections.Add(new HeldCartProjection(release), ProjectionLifecycle.Async), plugin);

    private MartenApi WithHeldSubscription() =>
        MartenApi.WithProjections(database, options => options.Events.Subscribe(new HeldCartSubscription(release)));

    private MartenApi WithFailingSubscription() =>
        MartenApi.WithProjections(database, options => options.Events.Subscribe(new FailingCartSubscription()));

    private MartenApi WithFailingProjection(bool skipApplyErrors) =>
        MartenApi.WithProjections(database, options =>
        {
            options.Projections.Add<OrderStatusProjection>(ProjectionLifecycle.Async);
            options.Projections.Errors.SkipApplyErrors = skipApplyErrors;
        });

    private void ListenToSpans()
    {
        listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Ogooreck" or "Ogooreck.Marten",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
    }

    [Fact]
    public async Task ProjectionStillBehindAtTheDeadline_FailsSayingHowFarItGot()
    {
        await using var app = WithHeldProjection();
        await using var shop = app.With(spec => spec.Clock(clock).Deadline(TimeSpan.FromSeconds(2)).CatchUp(_ =>
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            return Task.CompletedTask;
        }));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given().When(AddProduct(cartId, "socks")).Then([], ct));

        Assert.StartsWith($"When request POST /carts/{cartId}/products: the app didn't catch up within 00:00:02.", error.Message);
        Assert.Contains(" Marten projection HeldCart:All: processed up to event 0 of 1.", error.Message);
        release.Set();
    }

    [Fact]
    public async Task SubscriptionStillBehindAtTheDeadline_FailsSayingHowFarItGot()
    {
        await using var app = WithHeldSubscription();
        await using var shop = app.With(spec => spec.Clock(clock).Deadline(TimeSpan.FromSeconds(2)).CatchUp(_ =>
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            return Task.CompletedTask;
        }));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given().When(AddProduct(cartId, "socks")).Then([], ct));

        Assert.StartsWith($"When request POST /carts/{cartId}/products: the app didn't catch up within 00:00:02.", error.Message);
        Assert.Contains(" Marten subscription HeldCartSubscription:All: processed up to event 0 of 1.", error.Message);
        release.Set();
    }

    [Fact]
    public async Task ProjectionFailingWithSkippingOff_FailsTheStepAtOnce()
    {
        await using var app = WithFailingProjection(skipApplyErrors: false);
        await using var shop = app.With(spec => spec.Clock(clock).Deadline(TimeSpan.FromSeconds(30)));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given().When(CheckOut(cartId)).Then([], ct));

        Assert.StartsWith(
            $"When request POST /carts/{cartId}/checkout: Marten projection OrderStatus:All failed on OrderPlaced {Json}: Failure to apply event #2",
            error.Message);
    }

    [Fact]
    public async Task SubscriptionReportingACriticalFailure_FailsTheStepAtOnceWithItsError()
    {
        await using var app = WithFailingSubscription();
        await using var shop = app.With(spec => spec.Clock(clock).Deadline(TimeSpan.FromSeconds(30)));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given().When(AddProduct(cartId, "socks")).Then([], ct));

        Assert.StartsWith(
            $"When request POST /carts/{cartId}/products: Marten subscription FailingCartSubscription:All failed on ProductAdded",
            error.Message);
        Assert.Contains("can't be forwarded.", error.Message);
    }

    [Fact]
    public async Task ExpectingTheProjectionToFailOnTheEventItFailedOn_Passes()
    {
        await using var app = WithFailingProjection(skipApplyErrors: false);
        await using var shop = app.With(spec => spec.Clock(clock).Deadline(TimeSpan.FromSeconds(30)));

        await shop.Given().When(CheckOut(cartId)).Then([
            ExpectResponse(NoContent),
            EventStore.Marten.ExpectProjectionFailure<OrderStatus>(new OrderPlaced(cartId)),
            EventStore.Marten.ExpectConsumerFailure(new OrderPlaced(cartId))
        ], ct);
    }

    [Fact]
    public async Task WaitingOnlyForTheCartProjection_RunsTheNextStepWhileAnotherIsBehind()
    {
        await using var app = WithHeldProjection(EventStore.Marten.WaitingOnlyFor<CartView>());
        await using var shop = app.With(spec => spec.Clock(clock).Deadline(TimeSpan.FromSeconds(30)));

        await shop.Given(AddProduct(cartId, "socks"))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK, Body(new { products = new[] { "socks" } }))], ct);
        release.Set();
    }

    [Fact]
    public async Task EventMartenSkips_LetsTheNextStepRunAndIsListedOnTheCatchUpSpan()
    {
        ListenToSpans();
        await using var app = WithFailingProjection(skipApplyErrors: true);
        await using var shop = app.With(spec => spec.Clock(clock).Deadline(TimeSpan.FromSeconds(30)));

        await shop.Given(CheckOut(cartId)).When(GetCart(cartId)).Then([ExpectResponse(NotFound)], ct);

        var skipped = stopped.Where(span => span.DisplayName == "catch-up")
            .Select(span => span.GetTagItem("ogooreck.catch_up.skipped"))
            .OfType<string[]>()
            .SelectMany(items => items)
            .Single(item => item.Contains(cartId.ToString()));
        Assert.StartsWith($"Marten projection OrderStatus:All skipped OrderPlaced {Json}: Failure to apply event #2", skipped);
    }

    [Fact]
    public async Task ExpectingTheProjectionToSkipTheEventMartenSkipped_Passes()
    {
        await using var app = WithFailingProjection(skipApplyErrors: true);
        await using var shop = app.With(spec => spec.Clock(clock).Deadline(TimeSpan.FromSeconds(30)));

        await shop.Given().When(CheckOut(cartId)).Then([
            EventStore.Marten.ExpectProjectionSkipped<OrderStatus>(new OrderPlaced(cartId)),
            EventStore.Marten.ExpectConsumerSkip(new OrderPlaced(cartId))
        ], ct);
    }

    [Fact]
    public async Task AppWithAsyncProjectionsAndNoDaemon_ReturnsAtOnceSayingTheDaemonIsNotRunning()
    {
        ListenToSpans();
        await using var app = MartenApi.WithoutDaemon(database);
        await using var shop = app.With(spec => spec.Clock(clock).Deadline(TimeSpan.FromSeconds(30)));

        await shop.Given().When(AddProduct(cartId, "socks")).Then([ExpectResponse(NoContent)], ct);

        Assert.Contains(stopped, span => span.DisplayName == "Marten wait for the async projections"
                                         && span.GetTagItem("ogooreck.marten.daemon_running") is false);
    }
}
