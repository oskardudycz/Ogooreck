using Ogooreck.Assertions;
using Ogooreck.Kafka.Tests.Fixtures;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Kafka.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Kafka.Tests.Decorating;

public class UnresponsiveBrokerTests
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task CatchingUpWhenTheBrokerStopsAnswering_FailsSayingTheBrokerDidNotAnswer()
    {
        await using var broker = new KafkaBroker();
        await broker.InitializeAsync();
        await broker.App.Given().When(GetCart(Guid.NewGuid())).Then([ExpectResponse(OK)], ct);
        await using var shop = broker.App.With(spec => spec.Deadline(TimeSpan.FromSeconds(2)));

        try
        {
            var error = await Assert.ThrowsAsync<AssertionException>(() =>
                shop.Given().When(Action(_ => broker.StopAnswering())).Then([], ct));

            Assert.Contains($"Kafka consumer group {AppSettings.Shared.ShippingGroupId}: the broker did not answer the end offsets request.",
                error.Message);
        }
        finally
        {
            await broker.AnswerAgain();
        }
    }

    [Fact]
    public async Task StartingThePluginWhenTheBrokerStopsAnswering_FailsTheFirstStepAtTheDeadline()
    {
        await using var broker = new KafkaBroker();
        await broker.InitializeAsync();
        var app = AppSettings.Own(await broker.NewTopic()) with { Deadline = TimeSpan.FromSeconds(2) };
        await using var shop = new KafkaApi(broker, app, Messaging.Kafka);
        await broker.StopAnswering();

        try
        {
            var error = await Assert.ThrowsAsync<AssertionException>(() =>
                shop.Given().When(GetCart(Guid.NewGuid())).Then([ExpectResponse(OK)], ct));

            Assert.Equal("When request: plugin KafkaPlugin`2 didn't start within 00:00:02.", error.Message);
        }
        finally
        {
            await broker.AnswerAgain();
        }
    }
}
