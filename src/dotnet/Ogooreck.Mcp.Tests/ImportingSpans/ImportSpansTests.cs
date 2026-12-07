using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;
using static Ogooreck.Mcp.Tests.Fixtures.ToolResults;

namespace Ogooreck.Mcp.Tests.ImportingSpans;

public class ImportSpansTests(McpServer server, CollectedFile collected): IClassFixture<McpServer>, IClassFixture<CollectedFile>
{
    [Fact]
    public async Task ImportingACollectorsFile_GivesTheOtherToolsTheSpansOfThatRun()
    {
        var file = collected.Path;

        var imported = await server.Call("ogooreck_import_spans", new() { ["path"] = file });

        Assert.Matches($"^imported [1-9][0-9]* spans from {file}$", Text(imported));
        var test = Assert.Single(Structured<Mcp.TestSpans>(await server.Call("ogooreck_test_spans",
            new() { ["test"] = "RespondsWithOk$" })).Runs);
        Assert.Equal(FailingTest, test.Test);
        Assert.Equal(FailingWhen, test.Location);
        Assert.NotNull(test.Run.Error);
    }

    [Fact]
    public async Task ImportingSpansWithArrayAttributes_KeepsThem()
    {
        await server.Call("ogooreck_import_spans", new() { ["path"] = collected.Path });

        var own = Assert.Single(await server.TestRunSpans(), span => span.Name == "own work" && span.Scope == Fixture);
        Assert.Equal("""["first","second"]""", own.Attributes["own.labels"].ToJsonString());
        Assert.Equal("[1,2]", own.Attributes["own.attempts"].ToJsonString());
    }

    [Fact]
    public async Task ImportingAttributesOfTypesItCannotShow_SkipsThemAndKeepsTheRest()
    {
        await server.Call("ogooreck_import_spans", new() { ["path"] = collected.Path });

        var span = Assert.Single(await server.TestRunSpans(), span => span.Name == "own map work");
        Assert.Equal("", span.Service);
        Assert.DoesNotContain("own.map", span.Attributes.Keys);
        Assert.Equal("kept", span.Attribute("own.name"));
    }

    [Fact]
    public async Task ImportingACollectorsFile_KeepsTheEventsOfEachSpan()
    {
        await server.Call("ogooreck_import_spans", new() { ["path"] = collected.Path });

        var span = Assert.Single(await server.TestRunSpans(), span => span.Name == "own map work");
        var step = Assert.Single(span.Events);
        Assert.Equal("own step", step.Name);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddTicks(15), step.Time);
        Assert.Equal("first", step.Attributes["own.step"].ToString());
    }

    [Fact]
    public async Task ImportingAnExport_KeepsTheEventsOfEachSpan()
    {
        await server.Call("ogooreck_import_spans", new() { ["path"] = collected.Path });
        var file = server.FileIn("run-with-events.json");
        await server.Call("ogooreck_export_spans", new() { ["path"] = file });

        await server.Call("ogooreck_import_spans", new() { ["path"] = file });

        var span = Assert.Single(await server.TestRunSpans(), span => span.Name == "own map work");
        Assert.Equal("own step", Assert.Single(span.Events).Name);
    }

    [Fact]
    public async Task ImportingAnExportWithoutEvents_ImportsItsSpans()
    {
        var file = server.FileIn("export-without-events.json");
        await File.WriteAllTextAsync(file, """
            [{"service":"shop","serviceInstance":"1","scope":"own","traceId":"5b8efff798038103d269b633813fc60c","spanId":"eee19b7ec3c1b174",
              "parentSpanId":null,"name":"own work","kind":"internal","start":"2026-12-06T10:00:00+00:00","end":"2026-12-06T10:00:01+00:00",
              "error":null,"attributes":{}}]
            """, TestContext.Current.CancellationToken);

        var imported = await server.Call("ogooreck_import_spans", new() { ["path"] = file });

        Assert.Equal($"imported 1 spans from {file}", Text(imported));
        Assert.Empty(Assert.Single(await server.TestRunSpans()).Events);
    }

    [Fact]
    public async Task ImportingAnExport_RestoresTheSpansOfThatRun()
    {
        await server.Call("ogooreck_import_spans", new() { ["path"] = collected.Path });
        var exported = await server.TestRunSpans();
        var file = server.FileIn("saved-run.json");
        await server.Call("ogooreck_export_spans", new() { ["path"] = file });
        var empty = server.FileIn("nothing.pb");
        await File.WriteAllBytesAsync(empty, [], TestContext.Current.CancellationToken);
        await server.Call("ogooreck_import_spans", new() { ["path"] = empty });

        var imported = await server.Call("ogooreck_import_spans", new() { ["path"] = file });

        Assert.Equal($"imported {exported.Length} spans from {file}", Text(imported));
        Assert.Equal(FailingTest, Assert.Single(Structured<Mcp.TestSpans>(await server.Call("ogooreck_test_spans",
            new() { ["test"] = "RespondsWithOk$" })).Runs).Test);
    }

    [Fact]
    public async Task ImportingAJsonFileThatNoExportWrote_IsAnError()
    {
        var file = server.FileIn("not-an-export.json");
        await File.WriteAllTextAsync(file, "{ \"spans\": 1 }", TestContext.Current.CancellationToken);

        var imported = await server.Call("ogooreck_import_spans", new() { ["path"] = file });

        Assert.True(imported.IsError);
        Assert.Contains($"{file} is not a file that ogooreck_export_spans wrote.", Text(imported));
    }

    [Fact]
    public async Task ImportingSpans_ReplacesTheSpansOfTheLastTestRun()
    {
        await server.TestRun(Fixture);
        var file = server.FileIn("empty.pb");
        await File.WriteAllBytesAsync(file, [], TestContext.Current.CancellationToken);

        var imported = await server.Call("ogooreck_import_spans", new() { ["path"] = file });

        Assert.Equal($"imported 0 spans from {file}", Text(imported));
        Assert.Empty(await server.TestRunSpans());
    }

    [Theory]
    [InlineData("text", new byte[] { (byte)'n', (byte)'o', (byte)'t', (byte)' ', (byte)'s', (byte)'p', (byte)'a', (byte)'n', (byte)'s' })]
    [InlineData("broken message", new byte[] { 0, 0, 0, 1, 0xFF })]
    public async Task ImportingAFileThatIsNotFromACollector_IsAnError(string name, byte[] content)
    {
        var file = server.FileIn($"{name}.pb");
        await File.WriteAllBytesAsync(file, content, TestContext.Current.CancellationToken);

        var result = await server.Call("ogooreck_import_spans", new() { ["path"] = file });

        Assert.True(result.IsError);
        Assert.Contains($"{file} is not a file that the OpenTelemetry Collector's file exporter wrote with format: proto", Text(result));
    }

    [Fact]
    public async Task ImportingAMissingFile_IsAnError()
    {
        var file = server.FileIn("missing.pb");

        var result = await server.Call("ogooreck_import_spans", new() { ["path"] = file });

        Assert.True(result.IsError);
        Assert.Contains($"No file at {file}", Text(result));
    }
}
