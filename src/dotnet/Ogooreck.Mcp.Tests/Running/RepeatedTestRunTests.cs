using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Protocol;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;
using static Ogooreck.Mcp.Tests.Fixtures.ToolResults;

namespace Ogooreck.Mcp.Tests.Running;

public class RepeatedTestRunTests(McpServer server): IClassFixture<McpServer>
{
    [Fact]
    public async Task RepeatingTests_StopsAtTheFirstRunWithAFailure()
    {
        var run = await server.TestRun(Fixture, repeat: 3);

        Assert.Equal(1, run.Attempts);
        Assert.Equal("failed", run.Status);
        Assert.Equal(FailingTest, Assert.Single(run.FailedTests).Name);
        Assert.Equal(run.Spans, (await server.TestRunSpans()).Length);
    }

    [Fact]
    public async Task RepeatingTests_RunsThemAgainWhileTheyPass()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~RespondsWithCreated"], repeat: 2);

        Assert.Equal(2, run.Attempts);
        Assert.Equal(new TestCounts(1, 1, 0, 0), run.Tests);
        Assert.Equal("passed", run.Status);
        Assert.Empty(run.RunErrors);
    }

    [Fact]
    public async Task RepeatingTestsForAWhile_RunsThemAgainWhileTheyPassAndTimeIsLeft()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~RespondsWithCreated"], repeat: 2,
            repeatFor: 600);

        Assert.Equal(2, run.Attempts);
    }

    [Fact]
    public async Task RepeatingTestsForAWhile_StopsOnceTheTimeHasPassed()
    {
        await using var projectLock = await McpServer.LockProject(Fixture);
        var clock = new FakeTimeProvider { AutoAdvanceAmount = TimeSpan.FromSeconds(10) };
        var tool = new TestRunTool(new CollectedSpans(), new SpanForwarding(null), new SourceFiles(), clock);

        var run = await tool.TestRun(Path.Combine(SourceDirectory, Fixture),
            ["--no-build", "--configuration", Configuration, "--filter", "FullyQualifiedName~RespondsWithCreated"],
            repeatFor: 10, ct: TestContext.Current.CancellationToken);

        Assert.Equal(1, run.Attempts);
        Assert.Equal(0, run.ExitCode);
    }

    [Fact]
    public async Task RepeatingTestsForAWhile_StopsAtTheFirstRunWithAFailure()
    {
        var run = await server.TestRun(Fixture, repeatFor: 600);

        Assert.Equal(1, run.Attempts);
        Assert.Equal(FailingTest, Assert.Single(run.FailedTests).Name);
    }

    [Fact]
    public async Task RepeatingTestsUntilAFailure_StopsAtTheFirstOneThatMatches()
    {
        var run = await server.TestRun(Fixture, repeat: 3, repeatUntil: "RespondsWithOk");

        Assert.Equal(1, run.Attempts);
    }

    [Fact]
    public async Task RepeatingTestsUntilAFailure_RunsAgainAfterOneThatDoesNotMatch()
    {
        var run = await server.TestRun(Fixture, repeat: 2, repeatUntil: "a failure that never happens");

        Assert.Equal(2, run.Attempts);
        Assert.Equal(FailingTest, Assert.Single(run.FailedTests).Name);
    }

    [Fact]
    public async Task RepeatingTestsWhereOneAttemptIsMuchSlower_FlagsItAsADurationOutlier()
    {
        var project = Directory.CreateTempSubdirectory("ogooreck-mcp-outlier-");
        try
        {
            var counter = Path.Combine(project.FullName, "attempt.txt").Replace("\\", "\\\\");
            await File.WriteAllTextAsync(Path.Combine(project.FullName, "Outlier.Tests.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.11.0" />
                    <PackageReference Include="xunit.v3.mtp-off" Version="4.0.2" />
                    <PackageReference Include="xunit.runner.visualstudio" Version="4.0.1" PrivateAssets="all" />
                  </ItemGroup>
                </Project>
                """,
                TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(project.FullName, "OutlierTests.cs"),
                $$"""
                using System.IO;
                using System.Threading.Tasks;
                using Xunit;
                public class AttemptCounter
                {
                    public int Attempt { get; }
                    public AttemptCounter()
                    {
                        var path = "{{counter}}";
                        Attempt = File.Exists(path) ? int.Parse(File.ReadAllText(path)) + 1 : 1;
                        File.WriteAllText(path, Attempt.ToString());
                    }
                }
                public class OutlierTests(AttemptCounter counter) : IClassFixture<AttemptCounter>
                {
                    [Fact]
                    public Task SlowOnThirdAttempt() =>
                        counter.Attempt == 3 ? Task.Delay(1500) : Task.CompletedTask;
                }
                """,
                TestContext.Current.CancellationToken);

            var run = await server.TestRun(project.FullName, repeat: 3, build: true);

            Assert.Equal("passed", run.Status);
            Assert.Equal(3, run.Attempts);
            var outlier = Assert.Single(run.DurationOutliers);
            Assert.Equal("OutlierTests.SlowOnThirdAttempt", outlier.Name);
            Assert.True(outlier.MaxSeconds > outlier.MedianSeconds * 10);
            Assert.True(outlier.Ratio > 10);
        }
        finally
        {
            project.Delete(true);
        }
    }
}
