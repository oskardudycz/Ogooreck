using Ogooreck.Assertions;
using Ogooreck.Sample.Wolverine.Events;
using Ogooreck.Wolverine.Tests.Fixtures;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Wolverine.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Wolverine.Tests.API.Messages;

public class PublishedMessagesTests(AppApi api)
{
    private static readonly DateTimeOffset now = ShopApi.Now;

    private readonly Guid cartId = Guid.NewGuid();

    [Fact]
    public Task ExpectingExactlyTheMessagesTheWhenStepPublished_Passes() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([
                ExpectResponse(Accepted),
                ExpectPublished(new CartConfirmed(cartId, now), new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] })
            ], TestContext.Current.CancellationToken);

    [Fact]
    public async Task ObservingPublishesThroughTheHost_RecordsThePublishedMessages()
    {
        await api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId, now), new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] })],
                TestContext.Current.CancellationToken);

        Assert.Contains(AppApi.EveryPublishedMessage, envelope => envelope.Message is OrderPlaced placed && placed.CartId == cartId);
    }

    [Fact]
    public async Task ExpectingFewerMessagesThanTheAppPublished_FailsListingAllOfThem()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
        #region WolverineFailingExpectPublished
            api.Given(AddProduct(cartId, "socks"))
                .When(CheckOut(cartId))
                .Then([
                    ExpectPublished(
                        new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] })
                ], TestContext.Current.CancellationToken)
        #endregion
        );

        Assert.StartsWith(
            string.Join(Environment.NewLine,
                "Given:",
                $"  1. request POST /carts/{cartId}/products",
                $"When request POST /carts/{cartId}/checkout: ExpectPublished(...): expected 1 message, but the When step published 2.",
                "  Expected:",
                "    1. OrderPlaced {"),
            error.Message);
        Assert.Matches(@"\r?\n  Published by the When step:\r?\n    1\. CartConfirmed \{[^\n]*\}\r?\n    2\. OrderPlaced \{", error.Message);
    }

    [Fact]
    public async Task ExpectingTheMessagesInAnotherOrder_Fails()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(CheckOut(cartId))
                .Then([
                    ExpectPublished(new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] },
                        new CartConfirmed(cartId, now))
                ], TestContext.Current.CancellationToken));

        Assert.Contains("ExpectPublished(...): message 1: expected OrderPlaced, but found CartConfirmed.",
            error.Message);
    }

    [Fact]
    public async Task ExpectingAMessageWithAnotherFieldValue_Fails()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"), AddProduct(cartId, "shoes"))
                .When(CheckOut(cartId))
                .Then([
                    ExpectPublished(new CartConfirmed(cartId, now), new OrderPlaced(cartId) { Total = 20, Products = ["socks", "shoes"] })
                ], TestContext.Current.CancellationToken));

        Assert.Contains("message 2 (OrderPlaced): $.Total: expected <20>, but found <57.4>.", error.Message);
    }

    [Fact]
    public async Task ExpectingANestedListInAnotherOrder_Fails()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"), AddProduct(cartId, "shoes"))
                .When(CheckOut(cartId))
                .Then([
                    ExpectPublished(new CartConfirmed(cartId, now), new OrderPlaced(cartId) { Total = 57.4m, Products = ["shoes", "socks"] })
                ], TestContext.Current.CancellationToken));

        Assert.Contains("message 2 (OrderPlaced): $.Products[0]: expected <shoes>, but found <socks>.", error.Message);
    }

    [Fact]
    public async Task ExpectingMessagesAfterGivenStepsPublishedSome_LeavesTheGivenStepsMessagesOut()
    {
        await api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId))
            .Then([ExpectPublished(new CartConfirmed(cartId, now), new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] })],
                TestContext.Current.CancellationToken);

        Assert.Contains(AppApi.EveryPublishedMessage, envelope => envelope.Message is ProductAdded added && added.CartId == cartId);
    }

    [Fact]
    public async Task GivenStepsMessageArrivingDuringTheWhenStep_IsLeftOut()
    {
        await api.Given(AddProduct(cartId, "socks"), HoldLateArrival(cartId))
            .When(Request(async client =>
            {
                var released = await client.PostAsync($"/late-arrivals/{cartId}/release", null, TestContext.Current.CancellationToken);
                released.EnsureSuccessStatusCode();
                return await client.PostAsync($"/carts/{cartId}/checkout", null, TestContext.Current.CancellationToken);
            }))
            .Then([ExpectPublished(new CartConfirmed(cartId, now), new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] })],
                TestContext.Current.CancellationToken);

        Assert.Contains(AppApi.EveryPublishedMessage, envelope => envelope.Message is LateArrived late && late.CartId == cartId);
    }

    [Fact]
    public async Task ExpectingAMessageWhenNoneWasPublished_FailsListingNone()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given()
                .When(CheckOut(cartId))
                .Then([ExpectPublished(new OrderPlaced(cartId))],
                    TestContext.Current.CancellationToken));

        Assert.Contains("expected 1 message, but the When step published 0.", error.Message);
        Assert.Matches(@"Published by the When step:\s+\(none\)", error.Message);
    }

    [Fact]
    public async Task ExpectingMessagesOfARequest_MatchesThemByTheRequestsTraceId()
    {
        string? traceparent = null;

        await api.Given(AddProduct(cartId, "socks"))
            .When(Request(async (client, ctx) =>
            {
                traceparent = ctx.Traceparent;
                return await client.PostAsync($"/carts/{cartId}/checkout", null, TestContext.Current.CancellationToken);
            }))
            .Then([ExpectPublished(new CartConfirmed(cartId, now), new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] })],
                TestContext.Current.CancellationToken);

        var placed = Assert.Single(AppApi.EveryPublishedMessage, envelope => envelope.Message is OrderPlaced order && order.CartId == cartId);
        Assert.Equal(traceparent!.Split('-')[1], placed.ParentId!.Split('-')[1]);
    }

    [Fact]
    public Task ExpectingNothingPublishedWhenNothingWas_Passes() =>
        api.Given()
            .When(CheckOut(cartId))
            .Then([ExpectResponse(BadRequest), ExpectNothingPublished()],
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingNothingPublishedWhenMessagesWere_FailsListingThem()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(CheckOut(cartId))
                .Then([ExpectNothingPublished()], TestContext.Current.CancellationToken));

        Assert.StartsWith(
            $"Given:{Environment.NewLine}  1. request POST /carts/{cartId}/products{Environment.NewLine}When request POST /carts/{cartId}/checkout: ExpectNothingPublished(): expected no messages, but the When step published 2.",
            error.Message);
        Assert.Matches(@"Published by the When step:\s+1\. CartConfirmed \{[^\n]*\}\s+2\. OrderPlaced \{", error.Message);
    }

    [Fact]
    public async Task RunningAStep_UsesTheAssemblysSharedHost() =>
        await AssemblyHost.Record(api);
}
