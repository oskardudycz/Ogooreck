using System.Text.Json;
using ModelContextProtocol.Protocol;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;
using static Ogooreck.Mcp.Tests.Fixtures.ToolResults;

namespace Ogooreck.Mcp.Tests.Running;

public class TestRunTests(McpServer server, SharedRuns runs): IClassFixture<McpServer>
{
    [Fact]
    public async Task RunningAFailingTest_NamesItWithTheLocationOfItsRun()
    {
        var run = (await runs.Of(Fixture)).Result;

        Assert.Equal(new TestCounts(11, 2, 1, 8), run.Tests);
        Assert.Empty(run.NeverEnded);
        var failed = Assert.Single(run.FailedTests);
        Assert.Equal(FailingTest, failed.Name);
        Assert.Contains("expected <200 OK>, but found <201 Created>", failed.Message);
        var failedRun = Assert.Single(failed.Runs);
        Assert.Equal(FailingWhen, failedRun.Location);
    }

    [Fact]
    public async Task RunningTestsThatFailTheSameWay_ListsTheFailureOnceWithAllTheirNames()
    {
        var run = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~AppThatDoesNotStartTests", "--", "xUnit.Explicit=on")).Result;

        Assert.Equal(new TestCounts(2, 0, 2, 0), run.Tests);
        var failed = Assert.Single(run.FailedTests);
        Assert.Equal("Ogooreck.Mcp.Fixture.AppThatDoesNotStartTests.ReadingTheProductsTwice_RespondsWithOk", failed.Name);
        Assert.Equal(["Ogooreck.Mcp.Fixture.AppThatDoesNotStartTests.ReadingTheProducts_RespondsWithOk"], failed.FailedTheSameWay);
        Assert.Contains("No connection string named 'products'.", failed.Message);
    }

    [Fact]
    public async Task RunningTestsThatFailInTheirOwnCodeWithTheSameMessage_ListsEachOfThem()
    {
        var run = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~OwnCheckTests", "--", "xUnit.Explicit=on")).Result;

        Assert.Equal(["Ogooreck.Mcp.Fixture.OwnCheckTests.CheckingAnEmptyCatalog_FindsProducts", "Ogooreck.Mcp.Fixture.OwnCheckTests.CheckingAnEmptyCategory_FindsProducts"],
            run.FailedTests.Select(failed => failed.Name).Order(StringComparer.Ordinal));
        Assert.All(run.FailedTests, failed => Assert.Empty(failed.FailedTheSameWay));
    }

    [Fact]
    public async Task RunningAFailingTest_KeepsTheTrxReportWithItsFailure()
    {
        var run = (await runs.Of(Fixture)).Result;

        var trx = File.ReadAllText(Assert.Single(Directory.GetFiles(run.ResultsDirectory, "*.trx")));
        Assert.Contains("expected &lt;200 OK&gt;, but found &lt;201 Created&gt;", trx);
    }

    [Fact]
    public async Task RunningTestsWithArguments_PassesThemToDotnetTest()
    {
        var run = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~RespondsWithCreated")).Result;

        Assert.Equal(new TestCounts(1, 1, 0, 0), run.Tests);
        Assert.Empty(run.FailedTests);
        Assert.Empty(run.OutputTail);
        Assert.Empty(run.RunningWhenAborted);
        Assert.Empty(run.NeverEnded);
        Assert.Empty(run.Coverage);
    }

    [Fact]
    public async Task RunningTestsWithCoverage_ReturnsTheLinesAndBranchesNoTestRan()
    {
        var coverage = Assert.Single((await runs.Covering("Ogooreck.Sample.Api", Fixture, "--filter", "FullyQualifiedName~RespondsWithCreated")).Result.Coverage);

        Assert.Equal("Ogooreck.Sample.Api", coverage.Library);
        Assert.InRange(coverage.Lines.Covered, 1, coverage.Lines.Valid - 1);
        Assert.Equal(coverage.Lines.Valid - coverage.Lines.Covered, coverage.UncoveredLines.Sum(LineCount));
        Assert.All(coverage.UncoveredLines, lines => Assert.Matches(@"^src/dotnet/Ogooreck\.Sample\.Api/.+\.cs: \d+(-\d+)?(, \d+(-\d+)?)*$", lines));
        Assert.Equal(coverage.UncoveredLines.Length, coverage.UncoveredFiles);
        Assert.InRange(coverage.Branches.Covered, 0, coverage.Branches.Valid - 1);
        Assert.NotEmpty(coverage.PartlyCoveredBranches);
        Assert.All(coverage.PartlyCoveredBranches, branches => Assert.Matches(@"^src/dotnet/Ogooreck\.Sample\.Api/.+\.cs: \d+ \(\d+/\d+\)(, \d+ \(\d+/\d+\))*$", branches));
        Assert.Equal(coverage.PartlyCoveredBranches.Length, coverage.PartlyCoveredFiles);
    }

    [Fact]
    public async Task RunningTestingPlatformTestsWithCoverage_ReturnsTheLibrarysCoverage()
    {
        var coverage = Assert.Single((await runs.Covering("Ogooreck", TestingPlatformProject, "--framework", "net11.0")).Result.Coverage);

        Assert.Equal("Ogooreck", coverage.Library);
        Assert.InRange(coverage.Lines.Covered, 1, coverage.Lines.Valid - 1);
        Assert.Equal(25, coverage.UncoveredLines.Length);
        Assert.True(coverage.UncoveredFiles > 25);
        var counts = coverage.UncoveredLines.Select(LineCount).ToArray();
        Assert.Equal(counts.OrderDescending(), counts);
        Assert.True(coverage.PartlyCoveredBranches.Length <= 25);
    }

    [Fact]
    public async Task RunningTestsWithCoverageOfSomeFilesSortedByFile_ListsOnlyThoseUpToTheTop()
    {
        var whole = Assert.Single((await runs.Covering("Ogooreck", TestingPlatformProject, "--framework", "net11.0")).Result.Coverage);
        var coverage = Assert.Single((await runs.Covering(new CoverageScope("Ogooreck", "src/dotnet/Ogooreck/API/Telemetry/", 2, "file"),
            TestingPlatformProject, "--framework", "net11.0")).Result.Coverage);

        Assert.InRange(coverage.Lines.Valid, 1, whole.Lines.Valid - 1);
        Assert.Equal(2, coverage.UncoveredLines.Length);
        Assert.InRange(coverage.UncoveredFiles, 3, whole.UncoveredFiles - 1);
        Assert.All(coverage.UncoveredLines.Concat(coverage.PartlyCoveredBranches),
            file => Assert.StartsWith("src/dotnet/Ogooreck/API/Telemetry/", file));
        Assert.True(coverage.PartlyCoveredBranches.Length <= 2);
        Assert.Equal(coverage.UncoveredLines.Order(StringComparer.Ordinal), coverage.UncoveredLines);
    }

    [Fact]
    public async Task RunningTestsWithEachProjectsCoverageSettings_ReturnsTheCoverageOfTheLibraryEachCovers()
    {
        var coverage = Assert.Single((await runs.Of(TestingPlatformProject, "--framework", "net11.0", "--coverlet")).Result.Coverage);

        Assert.Equal("Ogooreck", coverage.Library);
        Assert.InRange(coverage.Lines.Covered, 1, coverage.Lines.Valid - 1);
        Assert.All(coverage.UncoveredLines, file => Assert.StartsWith("src/dotnet/Ogooreck/", file));
    }

    [Fact]
    public async Task RunningTestsWhoseCoverageReportsHaveAFilePrefix_ReturnsTheirCoverage()
    {
        var coverage = Assert.Single((await runs.Of(TestingPlatformProject, "--framework", "net11.0", "--coverlet",
            "--coverlet-file-prefix", TestingPlatformProject)).Result.Coverage);

        Assert.Equal("Ogooreck", coverage.Library);
        Assert.InRange(coverage.Lines.Covered, 1, coverage.Lines.Valid - 1);
    }

    [Fact]
    public async Task RunningTests_SavesTheSpansOfTheRunInAFileOfItsOwn()
    {
        var run = (await runs.Of(Fixture)).Result;
        var other = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~RespondsWithCreated")).Result;

        Assert.NotEqual(run.SpansFile, other.SpansFile);
        var spans = JsonSerializer.Deserialize<CollectedSpan[]>(await File.ReadAllTextAsync(run.SpansFile, TestContext.Current.CancellationToken),
            JsonSerializerOptions.Web)!;
        Assert.Equal(run.Spans, spans.Length);
        Assert.Contains(spans, span => span.Name == FailingTest);
    }

    [Fact]
    public async Task RunningTestsWithCoverageOfALibraryTheyNeverLoad_ReturnsNoLines()
    {
        var coverage = Assert.Single((await runs.Covering("Ogooreck.Missing", Fixture, "--no-such-option")).Result.Coverage);

        Assert.Equal(new CoverageCounts(0, 0), coverage.Lines);
        Assert.Empty(coverage.UncoveredLines);
    }

    private static int LineCount(string lines) =>
        lines[(lines.LastIndexOf(':') + 1)..].Split(',').Sum(range =>
        {
            var numbers = range.Split('-').Select(int.Parse).ToArray();
            return numbers[^1] - numbers[0] + 1;
        });

    [Fact]
    public async Task RunningTests_CollectsTheirSpansWithoutTheDotnetClis()
    {
        var server = (await runs.Of(Fixture, "--filter", "FullyQualifiedName~RespondsWithCreated")).Server;

        var spans = await server.TestRunSpans();
        Assert.NotEmpty(spans);
        Assert.DoesNotContain(spans, span => span.Service == "dotnet-cli");
    }

    [Theory]
    [InlineData(Fixture, new[] { "--filter", "FullyQualifiedName~RespondsWithCreated" }, new[] { "dotnet msbuild", "dotnet --version", "dotnet test" })]
    [InlineData(TestingPlatformProject, new[] { "--framework", "net11.0" }, new[] { "dotnet msbuild", "dotnet --version", "dotnet test --help", "dotnet test" })]
    public async Task RunningTests_TracesEachDotnetProcessItStarted(string project, string[] arguments, string[] processes)
    {
        var server = (await runs.Of(project, arguments)).Server;

        var started = (await server.TestRunSpans()).Where(span => span.Attributes.ContainsKey("process.command_args")).OrderBy(span => span.Start).ToArray();
        Assert.Equal(processes, started.Select(span => span.Name));
        Assert.All(started, span =>
        {
            Assert.Equal("0", span.Attribute("process.exit.code"));
            Assert.Equal("dotnet", span.Attributes["process.command_args"][0]!.GetValue<string>());
            Assert.True(span.Duration > TimeSpan.Zero);
        });
        Assert.Contains(arguments[^1], started[^1].Attributes["process.command_args"]!.AsArray().Select(item => item!.GetValue<string>()));
    }

    [Fact]
    public async Task RunningTests_TracesEachTestUnderTheDotnetTestThatRanIt()
    {
        var (server, run) = await runs.Of(Fixture);

        var spans = await server.TestRunSpans();
        var tests = spans.Where(span => span.Attributes.ContainsKey("test.framework")).ToArray();
        Assert.Equal(run.Tests.Passed + run.Tests.Failed, tests.Length);
        Assert.All(tests, test => Assert.Equal(test.Name, test.Attribute("test.case.name")));
        var failing = Assert.Single(tests, test => test.Name == FailingTest);
        Assert.Equal("fail", failing.Attribute("test.case.result.status"));
        var dotnetTest = Assert.Single(spans, span => span.Name == "dotnet test");
        Assert.All(tests, test =>
        {
            Assert.Equal((dotnetTest.TraceId, dotnetTest.SpanId), (test.TraceId, test.ParentSpanId));
            Assert.InRange(test.Start, dotnetTest.Start, dotnetTest.End);
        });
    }

    [Fact]
    public async Task RunningTests_SaysHowMuchOfEachSlowTestItsSpansCover()
    {
        var run = (await runs.Of(Fixture)).Result;

        var withOgooreck = Assert.Single(run.SlowestTests, test => test.Name == FailingTest);
        Assert.InRange(withOgooreck.SpanSeconds, double.Epsilon, withOgooreck.Seconds);
        Assert.Equal(0, Assert.Single(run.SlowestTests, test => test.Name.EndsWith(".WritingSpansOfItsOwn_ExportsThem", StringComparison.Ordinal)).SpanSeconds);
    }

    [Fact]
    public async Task RunningTests_ListsThemSlowestFirst()
    {
        var run = (await runs.Of(Fixture)).Result;

        Assert.Equal(run.Tests.Passed + run.Tests.Failed, run.SlowestTests.Length);
        Assert.Contains(run.SlowestTests, test => test.Name == FailingTest && test.Seconds > 0);
        Assert.Equal(run.SlowestTests.OrderByDescending(test => test.Seconds), run.SlowestTests);
        Assert.All(run.SlowestTests, test => Assert.Equal("net11.0", test.Framework));
        Assert.Equal(["net11.0"], run.Frameworks);
    }

    [Fact]
    public async Task RunningTestsOnSeveralFrameworks_NamesTheFrameworkOfEachTest()
    {
        var (server, run) = await runs.Of(TestingPlatformProject);

        Assert.Equal(["net10.0", "net11.0"], run.Frameworks);
        Assert.Equal(["net10.0", "net11.0"], run.SlowestTests.Select(test => test.Framework).Distinct().Order());
        var tests = (await server.TestRunSpans())
            .Where(span => span.Service == "Ogooreck.Mcp" && span.Attributes.ContainsKey("test.case.name")).ToArray();
        Assert.Equal(["net10.0", "net11.0"], tests.Select(test => test.Attribute("test.framework")).Distinct().Order());
    }

    [Fact]
    public async Task RunningNoTests_ReturnsTheEndOfTheOutput()
    {
        var run = (await runs.Of(Fixture, "--no-such-option")).Result;

        Assert.NotEqual(0, run.ExitCode);
        Assert.Equal(new TestCounts(0, 0, 0, 0), run.Tests);
        Assert.Contains(run.OutputTail, line => line.Contains("--no-such-option"));
    }

    [Fact]
    public async Task RunningATestingPlatformProject_RunsItOnEachOfItsFrameworks()
    {
        var run = (await runs.Of(TestingPlatformProject)).Result;

        Assert.Equal("Microsoft.Testing.Platform", run.Runner);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal(new TestCounts(4, 4, 0, 0), run.Tests);
        Assert.True(run.Spans > 0);
        Assert.Empty(run.NeverEnded);
    }

    [Fact]
    public async Task RunningATestingPlatformProjectWithArguments_PassesThemToDotnetTest()
    {
        var run = (await runs.Of(TestingPlatformProject, "--framework", "net11.0")).Result;

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(new TestCounts(2, 2, 0, 0), run.Tests);
    }

    [Fact]
    public async Task RunningAnFSharpProject_NamesTheTestAndTheLineOfEachStep()
    {
        var artifacts = Directory.CreateTempSubdirectory("ogooreck-mcp-artifacts-");
        try
        {
            var run = await server.TestRun("Ogooreck.Wolverine.FSharp.Tests",
                ["--artifacts-path", artifacts.FullName, "--framework", "net11.0"], build: true);

            Assert.Equal(0, run.ExitCode);
            var steps = Structured<SlowSteps>(await server.Call("ogooreck_slowest_steps", new() { ["top"] = 50 }));
            Assert.Contains(steps.Steps, step => step.Test == "CheckingOutTests.checking out, confirms the cart and places the order" &&
                                                 step.Location.StartsWith("src/dotnet/Ogooreck.Wolverine.FSharp.Tests/CheckingOutTests.fs:"));
        }
        finally
        {
            artifacts.Delete(true);
        }
    }

    [Fact]
    public async Task RunningAMissingProject_IsAnError()
    {
        var result = await server.Call("ogooreck_test_run", new() { ["project"] = "Ogooreck.Missing.Tests" });

        Assert.True(result.IsError);
        Assert.Contains($"No test project at {Path.Combine(SourceDirectory, "Ogooreck.Missing.Tests")}. The path is relative to {SourceDirectory}", Text(result));
    }

    [Fact]
    public async Task RunningAFolderWithoutAProject_IsAnError()
    {
        var result = await server.Call("ogooreck_test_run", new() { ["project"] = "Shared" });

        Assert.True(result.IsError);
        Assert.Contains("Cannot read the test runner of", Text(result));
    }
}
