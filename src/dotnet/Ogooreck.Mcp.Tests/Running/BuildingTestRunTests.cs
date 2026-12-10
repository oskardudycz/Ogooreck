using System.Text.Json;
using ModelContextProtocol.Protocol;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;
using static Ogooreck.Mcp.Tests.Fixtures.ToolResults;

namespace Ogooreck.Mcp.Tests.Running;

public class BuildingTestRunTests(McpServer server): IClassFixture<McpServer>
{
    [Fact]
    public async Task RunningTestsOfABuiltUnchangedProject_CompilesNothing()
    {
        var artifacts = Directory.CreateTempSubdirectory("ogooreck-mcp-artifacts-");
        try
        {
            string[] arguments = ["--artifacts-path", artifacts.FullName, "--filter", "FullyQualifiedName~RespondsWithCreated"];
            await server.TestRun(Fixture, arguments, build: true);
            var assembly = new FileInfo(Directory.GetFiles(Path.Combine(artifacts.FullName, "bin", Fixture), $"{Fixture}.dll",
                SearchOption.AllDirectories).Single());
            var built = assembly.LastWriteTimeUtc;

            await server.TestRun(Fixture, arguments, build: true);

            assembly.Refresh();
            Assert.Equal(built, assembly.LastWriteTimeUtc);
        }
        finally
        {
            artifacts.Delete(true);
        }
    }

    [Fact]
    public async Task RunningTestsOfADeterministicBuild_MapsTheSourcePathsToTheRepository()
    {
        var artifacts = Directory.CreateTempSubdirectory("ogooreck-mcp-artifacts-");
        try
        {
            var run = await server.TestRun(Fixture,
                ["--artifacts-path", artifacts.FullName, "-p:ContinuousIntegrationBuild=true", "--filter", "FullyQualifiedName~RespondsWithOk"],
                build: true);

            Assert.Equal(FailingWhen, Assert.Single(Assert.Single(run.FailedTests).Runs).Location);
            Assert.Contains("/_/", Assert.Single(run.FailedTests).StackTrace);
        }
        finally
        {
            artifacts.Delete(true);
        }
    }

    [Fact]
    public async Task RunningTestsOfAProjectThatDoesNotCompile_ReturnsEachBuildErrorOnce()
    {
        var project = Directory.CreateTempSubdirectory("ogooreck-mcp-broken-");
        try
        {
            var run = await RunBroken(project);

            Assert.NotEqual(0, run.ExitCode);
            var error = Assert.Single(run.BuildErrors);
            Assert.Equal(new BuildError("Broken.cs:1", "CS0029", "Cannot implicitly convert type 'string' to 'int'"), error);
            Assert.Empty(run.OutputTail);
        }
        finally
        {
            project.Delete(true);
        }
    }

    [Fact]
    public async Task RunningTestsOfAProjectUnderAnEmptyGitFolder_ReportsPathsFromTheProject()
    {
        var outside = Directory.CreateTempSubdirectory("ogooreck-mcp-outside-");
        try
        {
            outside.CreateSubdirectory(".git");

            var run = await RunBroken(outside.CreateSubdirectory("Broken.Tests"));

            Assert.Equal("Broken.cs:1", Assert.Single(run.BuildErrors).Location);
        }
        finally
        {
            outside.Delete(true);
        }
    }

    [Fact]
    public async Task RunningTestsOfAProjectInAGitWorktree_ReportsPathsFromTheWorktree()
    {
        var worktree = Directory.CreateTempSubdirectory("ogooreck-mcp-worktree-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(worktree.FullName, ".git"), "gitdir: /repos/shop/.git/worktrees/shop",
                TestContext.Current.CancellationToken);

            var run = await RunBroken(worktree.CreateSubdirectory("Broken.Tests"));

            Assert.Equal("Broken.Tests/Broken.cs:1", Assert.Single(run.BuildErrors).Location);
        }
        finally
        {
            worktree.Delete(true);
        }
    }

    [Fact]
    public async Task RunningTestsOfAProjectWithBuildWarnings_GroupsThemByCodeWithCounts()
    {
        var project = Directory.CreateTempSubdirectory("ogooreck-mcp-warnings-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(project.FullName, "Warnings.Tests.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.11.0" />
                    <PackageReference Include="xunit.v3.mtp-off" Version="4.0.2" />
                    <PackageReference Include="xunit.runner.visualstudio" Version="4.0.1" PrivateAssets="all" />
                  </ItemGroup>
                </Project>
                """,
                TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(project.FullName, "WarningTests.cs"),
                """
                using Xunit;
                public class WarningTests
                {
                    [Fact]
                    public void PassesWithWarnings()
                    {
                        int first;
                        int second;
                        Assert.True(true);
                    }
                }
                """,
                TestContext.Current.CancellationToken);

            var run = await server.TestRun(project.FullName, build: true);

            Assert.Equal("passed", run.Status);
            var warning = Assert.Single(run.BuildWarnings, item => item.Code == "CS0168");
            Assert.Equal("WarningTests.cs:7", warning.Location);
            Assert.Equal(2, warning.Count);
        }
        finally
        {
            project.Delete(true);
        }
    }

    private async Task<TestRunResult> RunBroken(DirectoryInfo project)
    {
        await File.WriteAllTextAsync(Path.Combine(project.FullName, "Broken.Tests.csproj"),
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup></Project>""",
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(project.FullName, "Broken.cs"), "public class Broken { int Count => \"many\"; }",
            TestContext.Current.CancellationToken);
        return await server.TestRun(project.FullName, build: true);
    }
}
