using Ogooreck.Api.Tests.API.Messages.Fixtures;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Steps;

public class EventuallyTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadingEventually_ResendsUntilTheReadModelShowsTheChange()
    {
        var attempts = 0;

        await api.Given(AddProduct(cartId, "socks"))
            .When(Eventually(Request(client =>
                client.GetAsync($"/carts/{(++attempts < 3 ? Guid.NewGuid() : cartId)}", ct))))
            .Then([ExpectResponse(OK)], ct);

        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task ReadingEventually_KeepsEveryAttemptInTheSteps()
    {
        var attempts = 0;
        IReadOnlyList<RecordedStep> steps = [];

        await api.Given(AddProduct(cartId, "socks"))
            .When(Eventually(Request(client =>
                client.GetAsync($"/carts/{(++attempts < 3 ? Guid.NewGuid() : cartId)}", ct))))
            .Then([ExpectResponse(OK, ctx =>
            {
                steps = ctx.Steps;
                return [];
            })], ct);

        Assert.Equal([NotFound, NotFound, OK], steps[^1].Requests.Select(sent => sent.Response.StatusCode));
    }

    [Fact]
    public async Task ReadingEventuallyPastTheDeadline_FailsWithTheAttemptsAndTheLastResponse()
    {
        await using var spec = api.With(setup => setup.Deadline(TimeSpan.FromMilliseconds(200)));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given().When(Eventually(GetCart(cartId))).Then([ExpectResponse(OK)], ct));

        Assert.Matches(@"the response expectations still failed when the deadline of 00:00:00\.2000000 passed, after \d+ attempts\. Last response: 404 NotFound", error.Message);
    }

    [Fact]
    public async Task UsingEventuallyOnAnAction_IsAnArgumentError()
    {
        var error = Assert.Throws<ArgumentException>(() => Eventually(Action(_ => Task.CompletedTask)));

        Assert.StartsWith("Eventually(...) takes a Request(...) step", error.Message);
    }

    [Fact]
    public async Task UsingEventuallyInGiven_RepeatsUntilTheRequestSucceeds()
    {
        var attempts = 0;

        await api.Given(
                AddProduct(cartId, "socks"),
                Eventually(Request(client =>
                    client.GetAsync($"/carts/{(++attempts < 3 ? Guid.NewGuid() : cartId)}", ct))))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK)], ct);

        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task UsingEventuallyInGivenPastTheDeadline_FailsWithTheAttemptsAndTheLastResponse()
    {
        await using var spec = api.With(setup => setup.Deadline(TimeSpan.FromMilliseconds(200)));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given(Eventually(GetCart(cartId)))
                .When(GetCart(cartId))
                .Then([ExpectResponse(NotFound)], ct));

        Assert.Matches(@"Given step 1 eventually request GET /carts/[^:]+: the response expectations still failed when the deadline of 00:00:00\.2000000 passed, after \d+ attempts\. Last response: 404 NotFound", error.Message);
    }

    [Fact]
    public async Task RunningAGivenStepWithoutCatchUp_SkipsTheCatchUpAfterThatStep()
    {
        var catchUps = 0;
        var tracks = 0;
        await using var spec = api.With(setup => setup
            .CatchUp(_ =>
            {
                catchUps++;
                return Task.CompletedTask;
            })
            .CatchUp(async (step, token) =>
            {
                tracks++;
                await step(token);
            }));

        await spec.Given(WithoutCatchUp(AddProduct(cartId, "socks")))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK)], ct);

        Assert.Equal(1, catchUps);
        Assert.Equal(1, tracks);
    }

    [Fact]
    public async Task RunningAGivenAttemptWithoutCatchUpOnAnotherApp_RunsOnThatAppAndAllowsFailure()
    {
        var catchUps = 0;
        await using var other = new ApiSpecification<Program>().CatchUp(_ =>
        {
            catchUps++;
            return Task.CompletedTask;
        });

        await api.Given(WithoutCatchUp(Attempt(On(other, GetCart(cartId)))))
            .When(GetCart(cartId))
            .Then([ExpectResponse(NotFound)], ct);

        Assert.Equal(1, catchUps);
    }

    [Fact]
    public async Task ReadingEventuallyWithOnlyMessageExpectations_SendsOnce()
    {
        var attempts = 0;
        var published = new Recorded<Observed>();
        await using var spec = api.With(setup => setup.Recording(published, observed => observed, _ => Task.CompletedTask));

        await spec.Given()
            .When(Eventually(Request(client => { attempts++; return client.GetAsync($"/carts/{cartId}", ct); })))
            .Then([ExpectNothingPublished()], ct);

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task PublishingWithoutAPublishFunction_FailsSayingHowToConfigureIt()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Publish(new OrderPlaced(cartId))).Then([], ct));

        Assert.Contains("Publish(...) needs a publish function, but none is configured", error.Message);
    }

    [Fact]
    public async Task CancellingAsTheEventualResponseArrives_StopsBeforeCheckingIt()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var responseChecked = false;
        var attempts = 0;
        var cancelledRequest = Request(async client =>
        {
            attempts++;
            var response = await client.GetAsync($"/carts/{cartId}", ct);
            await cancellation.CancelAsync();
            return response;
        });

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            api.Given().When(Eventually(cancelledRequest))
                .Then([ExpectResponse(NotFound, Satisfying(_ => responseChecked = true))], cancellation.Token));

        Assert.Equal($"Then was cancelled while the When eventually request GET /carts/{cartId} was running.",
            error.Message);
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.False(responseChecked);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task CancellingAsAMismatchedEventualResponseArrives_ReportsOnlyTheCancellation()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var cancelledRequest = Request(async client =>
        {
            var response = await client.GetAsync($"/carts/{cartId}", ct);
            await cancellation.CancelAsync();
            return response;
        });

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            api.Given().When(Eventually(cancelledRequest))
                .Then([ExpectResponse(OK)], cancellation.Token));

        Assert.Equal($"Then was cancelled while the When eventually request GET /carts/{cartId} was running.",
            error.Message);
        Assert.IsAssignableFrom<OperationCanceledException>(error.InnerException);
    }

    [Fact]
    public async Task CancellingWhileCatchingUp_SaysItWasWaitingForTheCatchUp()
    {
        using var cancellation = new CancellationTokenSource();
        await using var spec = api.With(setup => setup.CatchUp(token => Task.Delay(Timeout.Infinite, token)));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            spec.Given().When(Action(_ => { cancellation.CancelAfter(50); return Task.CompletedTask; }))
                .Then([], cancellation.Token));

        Assert.StartsWith("Then was cancelled while waiting for catch-up after the When action.", error.Message);
    }
}
