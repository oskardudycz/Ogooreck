using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.Assertions;
using Ogooreck.Testing;
using Ogooreck.Wolverine.Tests.Fixtures;
using Wolverine;
using Xunit;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Wolverine.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Wolverine.Tests.Tracking;

public class SessionTrackerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Guid cartId = Guid.NewGuid();

    private string Json => $"{{\"cartId\":\"{cartId}\"}}";

    private static AppApi App() => AppApi.WithDeadline(TimeSpan.FromSeconds(30));

    [Fact]
    public async Task ADeadLetteredMessage_LetsTheNextStepRun()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given(Publish(new RejectedShipment(cartId))).When(GetCart(cartId)).Then([], Ct);
    }

    [Fact]
    public async Task ExpectDeadLettered_OnTheMessageWolverineMovedToItsDeadLetterQueue_Passes()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given().When(Publish(new RejectedShipment(cartId))).Then([
            Messaging.Wolverine.ExpectDeadLettered(new RejectedShipment(cartId)),
            Messaging.Wolverine.ExpectConsumerSkip(new RejectedShipment(cartId))
        ], Ct);
    }

    [Fact]
    public async Task AMessageRequeuedOnEveryFailure_FailsTheStepOnItsFourthDelivery_WithTheHandlersException()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given().When(Publish(new RetriedShipment(cartId))).Then([], Ct));

        Assert.Equal(
            $"When publish: Wolverine handler of RetriedShipment failed on RetriedShipment {Json}: The warehouse of cart {cartId} is closed.",
            error.Message);
    }

    [Fact]
    public async Task ExpectHandlerFailure_OnTheMessageRequeuedOnEveryFailure_Passes()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given().When(Publish(new RetriedShipment(cartId))).Then([
            Messaging.Wolverine.ExpectHandlerFailure(new RetriedShipment(cartId)),
            Messaging.Wolverine.ExpectConsumerFailure(new RetriedShipment(cartId))
        ], Ct);
    }

    [Fact]
    public async Task ConsumerFailsAfter_FailsTheStepOnTheDeliveryAfterThatManyAttempts()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()).Use(Messaging.Wolverine.ConsumerFailsAfter(attempts: 1)));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given().When(Publish(new RetriedShipment(cartId))).Then([], Ct));

        Assert.StartsWith("When publish: Wolverine handler of RetriedShipment failed on RetriedShipment", error.Message);
    }

    [Fact]
    public async Task AnAppThatKeepsSending_DoesNotHoldTheNextRunAfterItsDeadline()
    {
        await using var app = AppApi.WithDeadline(TimeSpan.FromSeconds(2));
        await using (var passing = app.With(setup => setup.Clock(new PassingClock())))
            await Assert.ThrowsAsync<AssertionException>(() =>
                passing.Given().When(StartHeartbeat(cartId)).Then([], Ct));
        await using var frozen = app.With(setup => setup.Clock(new FakeTimeProvider()).Deadline(TimeSpan.FromSeconds(30)));

        await frozen.Given().When(GetCart(cartId)).Then([], Ct);
    }

    [Fact]
    public async Task AMessageToAnotherTransport_DoesNotHoldTheStep()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given().When(Publish(new ExternalNotice(cartId))).Then([], Ct);
    }

    [Fact]
    public async Task AScheduledMessage_DoesNotHoldTheStep()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given()
            .When(Action(async _ =>
            {
                await using var scope = app.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IMessageBus>()
                    .ScheduleAsync(new ScheduledReminder(cartId), TimeSpan.FromHours(1));
            }))
            .Then([], Ct);
    }
}
