using System.Text.Json;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;
using static Ogooreck.Mcp.Tests.Fixtures.ToolResults;

namespace Ogooreck.Mcp.Tests.ConcurrentSpans;

public class ConcurrentSpansTests(SharedRuns runs)
{
    [Fact]
    public async Task AskingWhatRanDuringASpan_ListsTheSpansWithTheirTestAndLocation()
    {
        var server = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~RespondsWithOk")).Server;

        var found = Structured<Mcp.ConcurrentSpans>(await server.Call("ogooreck_concurrent_spans",
            new() { ["pattern"] = "^POST /api/products" }));

        Assert.Equal(1, found.Matches);
        Assert.Equal(Fixture, found.Span.Service);
        Assert.StartsWith("POST /api/products", found.Span.Name);
        var step = Assert.Single(found.Spans, span => span.Name == "When request POST /api/products");
        Assert.Equal(FailingTest, step.Test);
        Assert.Equal(FailingWhen, step.Location);
        Assert.True(step.StartMilliseconds < 0);
        Assert.Equal(found.Total, found.Spans.Length);
    }

    [Fact]
    public async Task AskingWhatRanDuringAFailedRun_ListsTheSpansDuringThatRun()
    {
        var (server, run) = await runs.Of(Fixture, "--filter", "FullyQualifiedName~RespondsWithOk");
        var failed = Assert.Single(Assert.Single(run.FailedTests).Runs);

        var found = Structured<Mcp.ConcurrentSpans>(await server.Call("ogooreck_concurrent_spans",
            new() { ["pattern"] = failed.SpanId }));

        Assert.Equal(1, found.Matches);
        Assert.Equal("Ogooreck Given/When/Then", found.Span.Name);
        Assert.Equal(FailingTest, found.Span.Test);
    }

    [Fact]
    public async Task AskingWhatRanDuringAFoundSpan_ListsTheSpansDuringIt()
    {
        var server = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~RespondsWithOk")).Server;
        var step = Assert.Single(Structured<Mcp.FoundSpans>(await server.Call("ogooreck_find_spans",
            new() { ["pattern"] = "^When request POST" })).Spans, span => span.Name == "When request POST /api/products");

        var found = Structured<Mcp.ConcurrentSpans>(await server.Call("ogooreck_concurrent_spans",
            new() { ["pattern"] = step.SpanId }));

        Assert.Equal("When request POST /api/products", found.Span.Name);
    }

    [Fact]
    public async Task AskingWhatRanDuringASpan_LeavesOutItsParentsAndChildren()
    {
        var server = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~RespondsWithOk")).Server;

        var found = Structured<Mcp.ConcurrentSpans>(await server.Call("ogooreck_concurrent_spans",
            new() { ["pattern"] = "^When request POST" }));

        Assert.DoesNotContain(found.Spans, span => span.Name is "Ogooreck Given/When/Then" or "catch-up");
        Assert.Contains(found.Spans, span => span.Service == Fixture);
    }

    [Fact]
    public async Task AskingWhatRanDuringASpanInOneService_LeavesOutOtherServices()
    {
        var server = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~RespondsWithOk")).Server;

        var found = Structured<Mcp.ConcurrentSpans>(await server.Call("ogooreck_concurrent_spans",
            new() { ["pattern"] = "^When request POST", ["service"] = Fixture }));

        Assert.NotEmpty(found.Spans);
        Assert.All(found.Spans, span => Assert.Equal(Fixture, span.Service));
        Assert.Equal(found.Total, found.Spans.Length);
    }

    [Fact]
    public async Task AskingWhatRanDuringASpanWithALimitOrAFile_ReturnsUpToTheLimitOrWritesTheFile()
    {
        var server = (await runs.Of(Fixture)).Server;
        var file = server.FileIn("concurrent.json");

        var limited = Structured<Mcp.ConcurrentSpans>(await server.Call("ogooreck_concurrent_spans",
            new() { ["pattern"] = "^POST /api/products", ["limit"] = 1 }));
        var written = Structured<Mcp.ConcurrentSpans>(await server.Call("ogooreck_concurrent_spans",
            new() { ["pattern"] = "^POST /api/products", ["filename"] = file }));

        Assert.Single(limited.Spans);
        Assert.True(limited.Total > 1);
        Assert.Empty(written.Spans);
        Assert.Equal(file, written.File);
        var spans = JsonSerializer.Deserialize<ConcurrentSpan[]>(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken),
            JsonSerializerOptions.Web)!;
        Assert.Equal(limited.Total, spans.Length);
    }

    [Fact]
    public async Task AskingWhatRanDuringASpanOutsideAnOgooreckRun_ListsThemWithoutTestOrLocation()
    {
        var server = (await runs.Of(Fixture)).Server;

        var found = Structured<Mcp.ConcurrentSpans>(await server.Call("ogooreck_concurrent_spans",
            new() { ["pattern"] = "^own work$" }));

        Assert.Equal("own work", found.Span.Name);
        Assert.Null(found.Span.Test);
        Assert.Null(found.Span.Location);
    }

    [Fact]
    public async Task AskingWhatRanDuringASpanThatDoesNotExist_IsAnError()
    {
        var server = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~RespondsWithCreated")).Server;

        var result = await server.Call("ogooreck_concurrent_spans", new() { ["pattern"] = "^no such span$" });

        Assert.True(result.IsError);
        Assert.Contains("No span matches ^no such span$", Text(result));
    }
}
