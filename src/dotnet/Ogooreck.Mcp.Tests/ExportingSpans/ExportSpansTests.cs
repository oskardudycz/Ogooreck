using System.Text.Json;
using ModelContextProtocol.Protocol;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;
using static Ogooreck.Mcp.Tests.Fixtures.ToolResults;

namespace Ogooreck.Mcp.Tests.ExportingSpans;

public class ExportSpansTests(SharedRuns runs)
{
    [Fact]
    public async Task ExportingSpans_WritesAllSpansOfTheLastRun()
    {
        var (server, run) = await runs.Of(Fixture);

        var spans = await server.TestRunSpans();

        Assert.Equal(run.Spans, spans.Length);
        Assert.Contains(spans, span => span.Attributes.GetValueOrDefault("code.function.name")?.GetValue<string>() == FailingTest);
    }

    [Fact]
    public async Task ExportingSpansOfAnAppThatExportsItsOwn_WritesEachSpanOnce()
    {
        var server = (await runs.Of(Fixture)).Server;

        var spans = await server.TestRunSpans();

        Assert.Contains(spans, span => span.Name == "POST /api/products/");
        Assert.Empty(spans.GroupBy(span => (span.TraceId, span.SpanId)).Where(same => same.Count() > 1).Select(same => same.First().Name));
    }

    [Fact]
    public async Task ExportingSpansWithArrayAttributes_WritesThemAsArrays()
    {
        var server = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~WritingSpansOfItsOwn_ExportsThem")).Server;

        var spans = await server.TestRunSpans();

        var own = Assert.Single(spans, span => span.Name == "own work");
        Assert.Equal("""["first","second"]""", own.Attributes["own.labels"].ToJsonString());
    }
}
