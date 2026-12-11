using System.Text.Json;
using ModelContextProtocol;

namespace Ogooreck.Mcp;

public sealed class TestRunner(SpanReceiver receiver, CollectedSpans collected, TimeProvider clock)
{
    public const string VSTest = "VSTest";
    public const string TestingPlatform = "Microsoft.Testing.Platform";
    public const string TrxLogger = "--logger trx";
    public const string DotnetTestOutput = "dotnet test output";

    private readonly DotnetProcess dotnet = new(receiver, collected, clock);

    public async Task<TestProcess> Run(string project, string[] arguments, string results, double? hangTimeout,
        string? coverage, CancellationToken ct)
    {
        EnsureExists(project);
        if (IsSolution(project))
            return await RunSolution(project, arguments, results, hangTimeout, coverage, ct);

        var (runner, projectDirectory) = await DetectRunner(project, ct);
        var workingDirectory = await CreateRunnerGlobalJson(runner, projectDirectory, results, ct);
        return runner == VSTest
            ? await RunVsTest(project, arguments, results, workingDirectory, hangTimeout, coverage, ct)
            : await RunTestingPlatform("--project", project, arguments, results, workingDirectory, hangTimeout, coverage, ct);
    }

    private async Task<TestProcess> RunSolution(string solution, string[] arguments, string results, double? hangTimeout,
        string? coverage, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(solution))!;
        if (!SelectsTestingPlatform(directory))
            throw new McpException(
                $"ogooreck_test_run runs a solution only in the Microsoft.Testing.Platform mode, which no global.json of {directory} selects. Run each test project of the solution on its own, or select the mode with \"test\": {{ \"runner\": \"Microsoft.Testing.Platform\" }} in global.json.");

        return await RunTestingPlatform("--solution", solution, arguments, results, directory, hangTimeout, coverage, ct);
    }

    private async Task<TestProcess> RunVsTest(string project, string[] arguments, string results, string workingDirectory,
        double? hangTimeout, string? coverage, CancellationToken ct)
    {
        string[] command =
        [
            "test", project, "--logger", "trx", "--results-directory", results,
            .. VsTestCoverageArguments(coverage),
            .. arguments
        ];
        var result = await dotnet.Run(command, ct, workingDirectory, hangTimeout);
        return ToTestProcess(VSTest, TrxLogger, result);
    }

    private async Task<TestProcess> RunTestingPlatform(string targetOption, string target, string[] arguments, string results,
        string workingDirectory, double? hangTimeout, string? coverage, CancellationToken ct)
    {
        var (report, reportArguments) = await DetectTrxReport(["test", targetOption, target, .. arguments], workingDirectory, ct);
        string[] command =
        [
            "test", targetOption, target, .. reportArguments, "--no-ansi", "--results-directory", results,
            .. CoverletArguments(coverage),
            .. arguments
        ];
        var result = await dotnet.Run(command, ct, workingDirectory, hangTimeout);
        return ToTestProcess(TestingPlatform, report, result);
    }

    private async Task<(string Report, string[] Arguments)> DetectTrxReport(string[] testCommand, string workingDirectory,
        CancellationToken ct)
    {
        var help = await dotnet.Run([.. testCommand, "--help"], ct, workingDirectory, spanName: "dotnet test --help");
        var report = TestApplicationHelp.TrxReportOption(help.Output);
        return report is null ? (DotnetTestOutput, []) : (report, TestApplicationHelp.ReportArguments(report, help.Output));
    }

    private async Task<(string Runner, string ProjectDirectory)> DetectRunner(string project, CancellationToken ct)
    {
        var result = await dotnet.Run(
            ["msbuild", project, "-getProperty:IsTestingPlatformApplication", "-getProperty:MSBuildProjectDirectory"], ct);
        if (result.ExitCode != 0)
            throw new McpException($"Cannot read the test runner of {project}: {string.Join('\n', result.Output.TakeLast(10))}");

        var properties = JsonDocument.Parse(string.Join('\n', result.Output)).RootElement.GetProperty("Properties");
        var runner = properties.GetProperty("IsTestingPlatformApplication").GetString() == "true"
            ? TestingPlatform
            : VSTest;
        return (runner, properties.GetProperty("MSBuildProjectDirectory").GetString()!);
    }

    private async Task<string> CreateRunnerGlobalJson(string runner, string projectDirectory, string results,
        CancellationToken ct)
    {
        var version = await dotnet.Run(["--version"], ct, projectDirectory);
        var directory = Directory.CreateDirectory(Path.Combine(results, "dotnet-test")).FullName;
        var testRunner = runner == TestingPlatform ? $$""", "test": { "runner": "{{TestingPlatform}}" }""" : "";
        await File.WriteAllTextAsync(Path.Combine(directory, "global.json"),
            $$"""{ "sdk": { "version": "{{version.Output[0]}}", "rollForward": "disable" }{{testRunner}} }""", ct);
        return directory;
    }

    private static void EnsureExists(string project)
    {
        if (!File.Exists(project) && !Directory.Exists(project))
            throw new McpException(
                $"No test project at {Path.GetFullPath(project)}. The path is relative to {Directory.GetCurrentDirectory()}.");
    }

    private static bool IsSolution(string path) => Path.GetExtension(path) is ".slnx" or ".sln";

    private static bool SelectsTestingPlatform(string directory)
    {
        for (var folder = new DirectoryInfo(directory); folder is not null; folder = folder.Parent)
        {
            var file = Path.Combine(folder.FullName, "global.json");
            if (!File.Exists(file))
                continue;
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            return json.RootElement.TryGetProperty("test", out var test)
                   && test.TryGetProperty("runner", out var runner)
                   && runner.GetString() == TestingPlatform;
        }

        return false;
    }

    private static string[] VsTestCoverageArguments(string? coverage) =>
        coverage is null ? [] : ["--collect", $"XPlat Code Coverage;Format=json;Include=[{coverage}]*"];

    private static string[] CoverletArguments(string? coverage) =>
        coverage is null ? [] : ["--coverlet", "--coverlet-output-format", "json", "--coverlet-include", $"[{coverage}]*"];

    private static TestProcess ToTestProcess(string runner, string resultsFrom, DotnetResult result) =>
        new(runner, resultsFrom, result.ExitCode, result.Output, result.Span, result.Hung);
}

public sealed record TestProcess(string Runner, string ResultsFrom, int ExitCode, string[] Output, CollectedSpan Span, bool Hung);
