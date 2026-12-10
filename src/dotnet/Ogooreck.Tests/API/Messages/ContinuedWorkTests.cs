using System.Diagnostics;
using Ogooreck.API;
using Xunit;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Tests.API.Telemetry.OtlpPayloads;

namespace Ogooreck.Tests.API.Messages;

public class ContinuedWorkTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Guid cartId = Guid.NewGuid();
    private readonly Recorded<object> items = new();
    private string? givenTraceparent;

    [Fact]
    public async Task ExpectingEventsOfContinuedWorkWhoseSpanArrivesOverOtlpAfterTheEvents_CountsThem()
    {
        await using var receiver = OtlpReceiver.Start();
        await using var api = For(() => Task.FromResult(new Uri("http://localhost"))).Telemetry(receiver);
        api.Appending(items, Read, _ => Task.CompletedTask);

        await api.Given(Adding(new OrderPlaced(cartId)))
            .When(ContinuingTheGivenStepsTrace(receiver, new CartClosed(cartId)))
            .Then([ExpectAppended(new CartClosed(cartId))], Ct);
    }

    [Fact]
    public async Task ExpectingMessagesOfContinuedWorkWhoseSpanArrivesOverOtlpAfterTheMessagesWithoutCatchUp_FindsThem()
    {
        await using var receiver = OtlpReceiver.Start();
        await using var api = For(() => Task.FromResult(new Uri("http://localhost"))).Telemetry(receiver);
        api.Recording(items, Read);

        await api.Given(Adding(new OrderPlaced(cartId)))
            .When(ContinuingTheGivenStepsTrace(receiver, new CartClosed(cartId)))
            .Then([ExpectPublished(new CartClosed(cartId))], Ct);
    }

    [Fact]
    public async Task ExpectingEventsOfWorkThatContinuesTheGivenStepsTraceFromAnotherContinuedTraceOverOtlp_CountsThemButNotTheGivenStepsEvents()
    {
        await using var receiver = OtlpReceiver.Start();
        await using var api = For(() => Task.FromResult(new Uri("http://localhost"))).Telemetry(receiver);
        api.Appending(items, Read, _ => Task.CompletedTask);

        await api.Given(Adding(new OrderPlaced(cartId)))
            .When(ContinuingTheGivenStepsTraceFromAnotherContinuedTrace(receiver, new CartClosed(cartId)))
            .Then([ExpectAppended(new CartClosed(cartId))], Ct);
    }

    [Fact]
    public async Task ExpectingMessagesOfWorkThatContinuesTheGivenStepsTraceFromAnotherContinuedTraceOverOtlpWithoutCatchUp_FindsThem()
    {
        await using var receiver = OtlpReceiver.Start();
        await using var api = For(() => Task.FromResult(new Uri("http://localhost"))).Telemetry(receiver);
        api.Recording(items, Read);

        await api.Given(Adding(new OrderPlaced(cartId)))
            .When(ContinuingTheGivenStepsTraceFromAnotherContinuedTrace(receiver, new CartClosed(cartId)))
            .Then([ExpectPublished(new CartClosed(cartId))], Ct);
    }

    [Fact]
    public async Task ExpectingEventsOfContinuedWorkWhoseSpansLinkToEachOtherOverOtlp_CountsThem()
    {
        await using var receiver = OtlpReceiver.Start();
        await using var api = For(() => Task.FromResult(new Uri("http://localhost"))).Telemetry(receiver);
        api.Appending(items, Read, _ => Task.CompletedTask);

        await api.Given(Adding(new OrderPlaced(cartId)))
            .When(ContinuingTheGivenStepsTraceWithLinksBothWays(receiver, new CartClosed(cartId)))
            .Then([ExpectAppended(new CartClosed(cartId))], Ct);
    }

    private TestStep Adding(object message) =>
        Action(ctx =>
        {
            givenTraceparent = ctx.Traceparent;
            items.Add(new Observed(message, ctx.Traceparent));
            return Task.CompletedTask;
        });

    private TestStep ContinuingTheGivenStepsTrace(OtlpReceiver receiver, object message) =>
        Action(ctx =>
        {
            var given = ActivityContext.Parse(givenTraceparent!, null);
            var when = ActivityContext.Parse(ctx.Traceparent, null);
            var continuing = ActivitySpanId.CreateRandom().ToHexString();
            items.Add(new Observed(message, $"00-{given.TraceId}-{continuing}-01"));
            items.Add(new SpanExport(receiver, TraceRequest(Linked(
                Span(given.TraceId.ToHexString(), continuing, given.SpanId.ToHexString(), "handle payment timeout"),
                (when.TraceId.ToHexString(), when.SpanId.ToHexString())))));
            return Task.CompletedTask;
        });

    private TestStep ContinuingTheGivenStepsTraceFromAnotherContinuedTrace(OtlpReceiver receiver, object message) =>
        Action(ctx =>
        {
            var given = ActivityContext.Parse(givenTraceparent!, null);
            var when = ActivityContext.Parse(ctx.Traceparent, null);
            var worker = ActivityTraceId.CreateRandom().ToHexString();
            var expiring = ActivitySpanId.CreateRandom().ToHexString();
            var handling = ActivitySpanId.CreateRandom().ToHexString();
            var continuing = ActivitySpanId.CreateRandom().ToHexString();
            items.Add(new Observed(message, $"00-{given.TraceId}-{continuing}-01"));
            items.Add(new SpanExport(receiver, TraceRequest(
                Linked(Span(worker, expiring, null, "expire authorization"),
                    (when.TraceId.ToHexString(), when.SpanId.ToHexString())),
                Span(worker, handling, expiring, "handle TimeOutPayment"),
                Linked(Span(given.TraceId.ToHexString(), continuing, given.SpanId.ToHexString(), "close cart"),
                    (worker, handling)))));
            return Task.CompletedTask;
        });

    private TestStep ContinuingTheGivenStepsTraceWithLinksBothWays(OtlpReceiver receiver, object message) =>
        Action(ctx =>
        {
            var given = ActivityContext.Parse(givenTraceparent!, null);
            var when = ActivityContext.Parse(ctx.Traceparent, null);
            var worker = ActivityTraceId.CreateRandom().ToHexString();
            var expiring = ActivitySpanId.CreateRandom().ToHexString();
            var continuing = ActivitySpanId.CreateRandom().ToHexString();
            items.Add(new Observed(message, $"00-{given.TraceId}-{continuing}-01"));
            items.Add(new SpanExport(receiver, TraceRequest(
                Linked(Span(worker, expiring, null, "expire authorization"),
                    (when.TraceId.ToHexString(), when.SpanId.ToHexString()),
                    (given.TraceId.ToHexString(), continuing)),
                Linked(Span(given.TraceId.ToHexString(), continuing, given.SpanId.ToHexString(), "close cart"),
                    (worker, expiring)))));
            return Task.CompletedTask;
        });

    private static Observed Read(object item)
    {
        if (item is SpanExport export)
        {
            export.SendOnce();
            return new Observed(export, null);
        }

        return (Observed)item;
    }

    private sealed class SpanExport(OtlpReceiver receiver, byte[] export)
    {
        private int sent;

        public void SendOnce()
        {
            if (Interlocked.Exchange(ref sent, 1) == 1)
                return;
            var content = new ByteArrayContent(export);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/x-protobuf");
            _ = new HttpClient().PostAsync(new Uri(receiver.Endpoint, "v1/traces"), content, Ct);
        }
    }

    private record OrderPlaced(Guid CartId);

    private record CartClosed(Guid CartId);
}
