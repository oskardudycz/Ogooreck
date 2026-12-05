using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.Api.Tests.API.Messages.Fixtures;
using Ogooreck.Api.Tests.Fixtures;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static Ogooreck.Api.Tests.API.Telemetry.TestSpans;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Telemetry;

public class CorrelatedTraceTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    private readonly Guid cartId = Guid.NewGuid();

    [Fact]
    public Task ExpectingACorrelatedTraceWhenAllSpansShareTheCorrelationId_Passes() =>
        api.Given(AddProduct(cartId, "socks"))
            .When(CheckOut(cartId, "c1"))
            .Then([
                ExpectTrace(Span("POST /carts/{id}/checkout", Span("publish OrderPlaced", Span("handle OrderPlaced")))),
                ExpectCorrelatedTrace()
            ], TestContext.Current.CancellationToken);

    [Fact]
    public async Task ExpectingACorrelatedTraceWhenASpanHasAnotherCorrelationId_FailsNamingTheSpanAndBothIds()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given()
                .When(Action(_ => Emit(
                    ("handle CartOpened", [(CorrelationId, "c1")]),
                    ("handle ProductAdded", [(CorrelationId, "c1")]),
                    ("handle OrderPlaced", [(CorrelationId, "c2")]))))
                .Then([ExpectCorrelatedTrace()], TestContext.Current.CancellationToken));

        Assert.StartsWith(
            "When action: ExpectCorrelatedTrace(): Span 'handle OrderPlaced' carries correlation 'c2', but its trace carries 'c1'.",
            error.Message);
        Assert.Contains("Finished spans of the test:", error.Message);
    }

    [Fact]
    public async Task ExpectingACorrelatedTraceWhenTheCausedSpanIsNotBelowItsCause_Fails()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given()
                .When(Action(_ => Emit(
                    ("publish OrderPlaced", [(CorrelationId, "c1"), (MessageId, "m1")]),
                    ("handle OrderPlaced", [(CorrelationId, "c1"), (CausationId, "m1")]))))
                .Then([ExpectCorrelatedTrace()], TestContext.Current.CancellationToken));

        Assert.StartsWith(
            "When action: ExpectCorrelatedTrace(): Span 'handle OrderPlaced' was caused by message m1, but is not below 'publish OrderPlaced' that handled it.",
            error.Message);
    }

    [Fact]
    public async Task ExpectingACorrelatedTraceWhenNoSpanHasACorrelationId_Fails()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, "socks"))
                .When(GetCart(cartId))
                .Then([ExpectCorrelatedTrace()], TestContext.Current.CancellationToken));

        Assert.StartsWith(
            $"Given:{Environment.NewLine}  1. request POST /carts/{cartId}/products{Environment.NewLine}When request GET /carts/{cartId}: ExpectCorrelatedTrace(): No span carries the attribute messaging.message.correlation_id.{Environment.NewLine}  Finished spans of the test:{Environment.NewLine}    POST /carts/{{id}}/products (trace ",
            error.Message);
    }

    [Fact]
    public async Task ExpectingACorrelatedTraceWhenTheCauseIsInAGivenStepsTrace_Fails()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(Action(_ => Emit(("publish OrderPlaced", [(CorrelationId, "c1"), (MessageId, "m1")]))))
                .When(Action(_ => Emit(("handle OrderPlaced", [(CorrelationId, "c1"), (CausationId, "m1")]))))
                .Then([ExpectCorrelatedTrace()], TestContext.Current.CancellationToken));

        Assert.StartsWith(
            $"Given:{Environment.NewLine}  1. action{Environment.NewLine}When action: ExpectCorrelatedTrace(): Span 'handle OrderPlaced' was caused by message m1, but is not below 'publish OrderPlaced' that handled it.",
            error.Message);
    }

    [Fact]
    public async Task ExpectingACorrelatedTraceWhenNoSpanHandledTheCause_Fails()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given()
                .When(Action(_ => Emit(("handle OrderPlaced", [(CorrelationId, "c1"), (CausationId, "m9")]))))
                .Then([ExpectCorrelatedTrace()], TestContext.Current.CancellationToken));

        Assert.StartsWith(
            "When action: ExpectCorrelatedTrace(): Span 'handle OrderPlaced' was caused by message m9, but no span handled that message.",
            error.Message);
    }

    [Fact]
    public async Task ExpectingACorrelatedTrace_ChecksOnceAfterCatchUp()
    {
        var handled = new Recorded<string>();
        string? whenTraceparent = null;
        var catchUps = 0;
        await using var spec = api.With(setup => setup
            .Recording(handled, message => new Observed(message, whenTraceparent), _ =>
            {
                catchUps++;
                if (whenTraceparent is not null && catchUps == 1)
                {
                    EmitBelow(whenTraceparent, "handle OrderPlaced late", (CorrelationId, "c1"));
                    handled.Add("OrderPlaced handled");
                }

                return Task.CompletedTask;
            }));

        await spec.Given()
            .When(Action(ctx =>
            {
                whenTraceparent = ctx.Traceparent;
                return Task.CompletedTask;
            }))
            .Then([ExpectCorrelatedTrace()], TestContext.Current.CancellationToken);

        Assert.Equal(2, catchUps);
    }

    [Fact]
    public async Task ExpectingACorrelatedTraceWhenASpanOfTheGivenStepEndsAfterTheWhenStep_ListsTheSpansInTheOrderOfTheSteps()
    {
        var source = new RecordingTelemetrySource();
        await using var spec = api.With(setup => setup.Telemetry(source));
        var given = default(ActivityContext);

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given(Action(context =>
                {
                    given = ActivityContext.Parse(context.Traceparent, null);
                    return Task.CompletedTask;
                }))
                .When(Action(context =>
                {
                    Finish(source, ActivityContext.Parse(context.Traceparent, null), "when");
                    Finish(source, given, "given");
                    return Task.CompletedTask;
                }))
                .Then([ExpectCorrelatedTrace()], TestContext.Current.CancellationToken));

        Assert.Matches($"Finished spans of the test:{Environment.NewLine}    given .*{Environment.NewLine}    when ", error.Message);
    }

    [Fact]
    public async Task ExpectingACorrelatedTraceWhileASpanNeverEnds_FailsAtTheDeadlineNamingIt()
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
                .Then([ExpectCorrelatedTrace()], TestContext.Current.CancellationToken));

        Assert.Equal("When action: the app didn't catch up within 00:00:02. spans of the When action: 1 open: never ending.", error.Message);
    }

    private static void Finish(RecordingTelemetrySource source, ActivityContext step, string name) =>
        source.Spans!.Add(new RecordedSpan(step.TraceId.ToHexString(), ActivitySpanId.CreateRandom().ToHexString(),
            step.SpanId.ToHexString(), name, new Dictionary<string, string>()));
}
