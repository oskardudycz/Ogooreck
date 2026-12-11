using System.Diagnostics;
using System.Net.Http.Json;
using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Mcp.Fixture;

public class ProductTests
{
    [Fact]
    public async Task RegisteringAProduct_RespondsWithCreated()
    {
        await using var api = For<Program>();

        await api.Given()
            .When(RegisterProduct())
            .Then([ExpectResponse(Created)], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RegisteringAProduct_RespondsWithOk()
    {
        await using var api = For<Program>();

        await api.Given()
            .When(RegisterProduct())
            .Then([ExpectResponse(OK)], TestContext.Current.CancellationToken);
    }

    [Fact(Explicit = true)]
    public async Task WaitingForAResponseThatNeverComes_Hangs()
    {
        await using var api = For<Program>();

        await api.Given(RegisterProduct())
            .When(Request(NeverResponds))
            .Then([ExpectResponse(OK)], TestContext.Current.CancellationToken);
    }

    [Fact(Explicit = true)]
    public async Task WaitingOnACatchUpThatNeverFinishes_HangsWithWaitState()
    {
        await using var api = For<Program>().CatchUp(new StuckCatchUp());

        await api.Given()
            .When(RegisterProduct())
            .Then([ExpectResponse(Created)], TestContext.Current.CancellationToken);
    }

    private sealed class StuckCatchUp: ICatchUp
    {
        public async Task CatchUp(CatchUpContext context)
        {
            context.NotCaughtUp("OrderStatus projection", "processed up to event 2 of 5");
            await Task.Delay(TimeSpan.FromMilliseconds(80), context.Token);
            context.NotCaughtUp("OrderStatus projection", "processed up to event 3 of 5");
            await Task.Delay(Timeout.Infinite, context.Token);
        }
    }

    [Fact(Skip = "Shows how a skipped test is counted.")]
    public void RegisteringAProductWithoutAName_IsSkipped() { }

    [Fact]
    public void WritingSpansOfItsOwn_ExportsThem()
    {
        using var activity = OwnSpans.StartActivity("own work");
        activity?.SetTag("own.done", true).SetTag("own.retried", false).SetTag("own.ratio", 0.5).SetTag("own.unknown", double.NaN)
            .SetTag("own.labels", new[] { "first", "second" }).SetTag("own.attempts", new[] { 1, 2 })
            .SetStatus(ActivityStatusCode.Ok);
    }

    private static readonly ActivitySource OwnSpans = new("Ogooreck.Mcp.Fixture");

    private static async Task<HttpResponseMessage> NeverResponds(HttpClient client)
    {
        await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
        return new HttpResponseMessage();
    }

    private static TestStep RegisterProduct() =>
        Request(client => client.PostAsJsonAsync("/api/products",
            new RegisterProductRequest($"mcp-{Guid.NewGuid()}", "Ogooreck"), TestContext.Current.CancellationToken));
}
