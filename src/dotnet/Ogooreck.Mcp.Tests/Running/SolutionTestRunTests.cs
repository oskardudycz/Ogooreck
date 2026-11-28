using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;
using static Ogooreck.Mcp.Tests.Fixtures.ToolResults;

namespace Ogooreck.Mcp.Tests.Running;

public class SolutionTestRunTests(McpServer server): IClassFixture<McpServer>
{
    [Fact]
    public async Task TestRun_OfASolution_RunsItsTestProjectsInOneDotnetTest()
    {
        var run = await server.TestRun(TestingPlatformSolution, ["--framework", "net11.0"]);

        Assert.Equal("Microsoft.Testing.Platform", run.Runner);
        Assert.Equal(["net11.0"], run.Frameworks);
        Assert.Equal(new TestCounts(2, 2, 0, 0), run.Tests);
        Assert.Single((await server.TestRunSpans()), span => span.Name == "dotnet test");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("""{ "test": {} }""")]
    [InlineData("""{ "test": { "runner": "VSTest" } }""")]
    public async Task TestRun_OfASolutionOutsideTheTestingPlatformMode_IsAnError(string? globalJson)
    {
        var folder = Directory.CreateTempSubdirectory("ogooreck-mcp-solution-");
        try
        {
            var solution = Path.Combine(folder.FullName, "Tests.slnx");
            await File.WriteAllTextAsync(solution, "<Solution />", TestContext.Current.CancellationToken);
            if (globalJson is not null)
                await File.WriteAllTextAsync(Path.Combine(folder.FullName, "global.json"), globalJson,
                    TestContext.Current.CancellationToken);

            var result = await server.Call("ogooreck_test_run", new() { ["project"] = solution });

            Assert.True(result.IsError);
            Assert.Contains("runs a solution only in the Microsoft.Testing.Platform mode", Text(result));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task TestRun_OfASolution_WithAHangTimeout_IsAnError()
    {
        var result = await server.Call("ogooreck_test_run",
            new() { ["project"] = TestingPlatformSolution, ["hangTimeout"] = 1 });

        Assert.True(result.IsError);
        Assert.Contains("hangTimeout works only for VSTest projects", Text(result));
    }
}
