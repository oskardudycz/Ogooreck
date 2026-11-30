using System.Text.Json;
using System.Text.Json.Nodes;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;
using static Ogooreck.Mcp.Tests.Fixtures.ToolResults;

namespace Ogooreck.Mcp.Tests.CriticalPath;

public class CriticalPathTests(McpServer server, SharedRuns runs): IClassFixture<McpServer>
{
    private const string SlowTest = "Shop.CartTests.PlacingAnOrder_ShipsIt";
    private static readonly DateTimeOffset Started = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task FollowingTheCriticalPathOfARun_LeadsThroughTheLastTestToItsStepsAndNamesTheUncoveredTime()
    {
        await ImportRunWithParallelTests();

        var path = await CriticalPathOf(new());

        Assert.Equal(new PathSegment("dotnet test", "Shop.Tests", "0000000000000001", 0, 0, 100, false), path.Span);
        Assert.Equal(
        [
            ("dotnet test", 1, 0d, 20d, true),
            (SlowTest, 1, 20, 70, false),
            (SlowTest, 2, 20, 5, true),
            ("Ogooreck Given/When/Then", 2, 25, 60, false),
            ("Given", 3, 25, 15, false),
            ("When request POST /carts", 3, 40, 45, false),
            (SlowTest, 2, 85, 5, true),
            ("dotnet test", 1, 90, 10, true)
        ], path.Segments.Select(segment => (segment.Name, segment.Depth, segment.StartMilliseconds, segment.Milliseconds, segment.Self)));
        Assert.Equal(40, path.SelfMilliseconds);
    }

    [Fact]
    public async Task FollowingTheCriticalPathOfATest_StartsAtItAndStopsAtTheDepth()
    {
        await ImportRunWithParallelTests();

        var path = await CriticalPathOf(new() { ["pattern"] = "PlacingAnOrder", ["depth"] = 1 });

        Assert.Equal((SlowTest, 0d, 70d), (path.Span.Name, path.Span.StartMilliseconds, path.Span.Milliseconds));
        Assert.Equal(
        [
            (SlowTest, 0d, 5d, true),
            ("Ogooreck Given/When/Then", 5, 60, false),
            (SlowTest, 65, 5, true)
        ], path.Segments.Select(segment => (segment.Name, segment.StartMilliseconds, segment.Milliseconds, segment.Self)));
    }

    [Fact]
    public async Task FollowingTheCriticalPathWithALimit_ReturnsUpToItAndCountsAllSegments()
    {
        await ImportRunWithParallelTests();

        var path = await CriticalPathOf(new() { ["limit"] = 2 });

        Assert.Equal(8, path.Total);
        Assert.Equal(["dotnet test", SlowTest], path.Segments.Select(segment => segment.Name));
    }

    [Fact]
    public async Task FollowingTheCriticalPathIntoAFile_WritesTheSegmentsThere()
    {
        await ImportRunWithParallelTests();
        var file = server.FileIn("critical-path.json");

        var path = await CriticalPathOf(new() { ["filename"] = file });

        Assert.Equal(file, path.File);
        Assert.Empty(path.Segments);
        Assert.Equal(8, JsonDocument.Parse(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken))
            .RootElement.GetArrayLength());
    }

    [Fact]
    public async Task FollowingTheCriticalPathOfATestRun_StartsBeforeTheFirstTestAndCoversTheWholeRun()
    {
        var (shared, _) = await runs.Of(Fixture);

        var path = Structured<CriticalPathResult>(await shared.Call("ogooreck_critical_path", new() { ["depth"] = 1 }));

        Assert.Equal("dotnet test", path.Span.Name);
        Assert.Equal(("dotnet test", true), (path.Segments[0].Name, path.Segments[0].Self));
        Assert.Contains(path.Segments, segment => segment.Name.StartsWith($"{Fixture}.", StringComparison.Ordinal));
        Assert.Equal(path.Span.Milliseconds, path.Segments.Sum(segment => segment.Milliseconds), tolerance: 0.001);
    }

    [Fact]
    public async Task FollowingTheCriticalPathOfASpanThatDoesNotExist_IsAnError()
    {
        await ImportRunWithParallelTests();

        var result = await server.Call("ogooreck_critical_path", new() { ["pattern"] = "no such span" });

        Assert.True(result.IsError);
        Assert.Contains("No span matches no such span.", Text(result));
    }

    [Fact]
    public async Task FollowingTheCriticalPathBeforeAnyTestRun_IsAnError()
    {
        await using var fresh = new McpServer();
        await fresh.InitializeAsync();

        var result = await fresh.Call("ogooreck_critical_path", new());

        Assert.True(result.IsError);
        Assert.Contains("No spans to follow. Run ogooreck_test_run first.", Text(result));
    }

    private async Task<CriticalPathResult> CriticalPathOf(Dictionary<string, object?> arguments) =>
        Structured<CriticalPathResult>(await server.Call("ogooreck_critical_path", arguments));

    private async Task ImportRunWithParallelTests()
    {
        CollectedSpan[] spans =
        [
            Span("1", null, "dotnet test", "Ogooreck.Mcp", 0, 100),
            Span("2", "1", "Shop.CartTests.OpeningACart", "Ogooreck.Mcp", 10, 50, Test("Shop.CartTests.OpeningACart")),
            Span("3", "1", SlowTest, "Ogooreck.Mcp", 20, 90, Test(SlowTest)),
            Span("4", "1", "Shop.CartTests.EmptyCart", "Ogooreck.Mcp", 60, 80, Test("Shop.CartTests.EmptyCart")),
            Span("5", null, "Ogooreck Given/When/Then", "Ogooreck", 10, 20, Name("Shop.CartTests.OpeningACart")),
            Span("6", null, "Ogooreck Given/When/Then", "Ogooreck", 25, 85, Name(SlowTest)),
            Span("7", "6", "Given", "Ogooreck", 25, 40, Name(SlowTest)),
            Span("8", "6", "When request POST /carts", "Ogooreck", 40, 85, Name(SlowTest)),
            Span("9", "8", "catch-up", "Ogooreck", 80, 85, Name(SlowTest))
        ];
        var file = server.FileIn($"spans-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(spans, JsonSerializerOptions.Web), TestContext.Current.CancellationToken);
        Assert.NotEqual(true, (await server.Call("ogooreck_import_spans", new() { ["path"] = file })).IsError);
    }

    private static CollectedSpan Span(string id, string? parent, string name, string scope, int start, int end,
        Dictionary<string, JsonNode>? attributes = null) =>
        new("Shop.Tests", "", scope, "0000000000000000000000000000000a", id.PadLeft(16, '0'), parent?.PadLeft(16, '0'), name,
            "internal", Started.AddMilliseconds(start), Started.AddMilliseconds(end), null, attributes ?? []);

    private static Dictionary<string, JsonNode> Test(string name) =>
        new() { ["test.case.name"] = name, ["test.framework"] = "net11.0" };

    private static Dictionary<string, JsonNode> Name(string test) => new() { ["test.case.name"] = test };
}
