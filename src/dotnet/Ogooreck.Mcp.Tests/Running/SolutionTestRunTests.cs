using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;
using static Ogooreck.Mcp.Tests.Fixtures.ToolResults;

namespace Ogooreck.Mcp.Tests.Running;

public class SolutionTestRunTests(McpServer server): IClassFixture<McpServer>
{
    [Fact]
    public async Task RunningTheTestsOfASolution_RunsItsProjectsInOneDotnetTest()
    {
        var run = await server.TestRun(TestingPlatformSolution, ["--framework", "net11.0"]);

        Assert.Equal("Microsoft.Testing.Platform", run.Runner);
        Assert.Equal(["net11.0"], run.Frameworks);
        Assert.Equal(new TestCounts(2, 2, 0, 0), run.Tests);
        Assert.Single((await server.TestRunSpans()), span => span.Name == "dotnet test");
    }

    [Fact]
    public async Task RunningASolutionWhoseProjectsShareAnAssemblyName_CountsTheTestsOfEach()
    {
        var run = await server.TestRun(SameAssemblyNameSolution, ["--framework", "net11.0"]);

        Assert.Equal("--report-trx", run.ResultsFrom);
        Assert.True(run.Tests == new TestCounts(4, 4, 0, 0), $"Counted {run.Tests}:\n{string.Join('\n', run.OutputTail)}");
    }

    [Fact]
    public async Task RunningASolutionWhoseTrxReportsAreNamedByTimeAndWhoseProjectsShareAnAssemblyName_CountsTheTestsOfEach()
    {
        var run = await server.TestRun(TimestampedTrxSolution, ["--framework", "net11.0"]);

        Assert.Equal("--report-trx", run.ResultsFrom);
        Assert.True(run.Tests == new TestCounts(4, 4, 0, 0), $"Counted {run.Tests}:\n{string.Join('\n', run.OutputTail)}");
    }

    [Fact]
    public async Task RunningASolutionOnAServerStartedInsideAnotherTestRun_CountsTheTestsOfEachProject()
    {
        await using var nested = new McpServer { Environment = new() { ["TESTINGPLATFORM_DOTNETTEST_EXECUTIONID"] = "outer-test-run" } };
        await nested.InitializeAsync();

        var run = await nested.TestRun(TimestampedTrxSolution, ["--framework", "net11.0"]);

        Assert.True(run.Tests == new TestCounts(4, 4, 0, 0), $"Counted {run.Tests}:\n{string.Join('\n', run.OutputTail)}");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("""{ "test": {} }""")]
    [InlineData("""{ "test": { "runner": "VSTest" } }""")]
    public async Task RunningTheTestsOfASolutionOutsideTheTestingPlatformMode_IsAnError(string? globalJson)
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
}
