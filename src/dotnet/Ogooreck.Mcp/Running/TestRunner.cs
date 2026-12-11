using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace Ogooreck.Mcp;

public sealed class TestRunner(SpanReceiver receiver, CollectedSpans collected, TimeProvider clock)
{
    public const string VSTest = "VSTest";
    public const string TestingPlatform = "Microsoft.Testing.Platform";
    public const string TrxLogger = "--logger trx";
    public const string DotnetTestOutput = "dotnet test output";

    public async Task<TestProcess> Run(string project, string[] arguments, string results, double? hangTimeout,
        string? coverage, CancellationToken ct)
    {
        if (!File.Exists(project) && !Directory.Exists(project))
            throw new McpException(
                $"No test project at {Path.GetFullPath(project)}. The path is relative to {Directory.GetCurrentDirectory()}.");

        if (Path.GetExtension(project) is ".slnx" or ".sln")
            return await RunSolution(project, arguments, results, hangTimeout, coverage, ct);

        var (runner, projectDirectory) = await RunnerOf(project, ct);
        var workingDirectory = await WithTestRunner(runner, projectDirectory, results, ct);
        if (runner == VSTest)
        {
            var vsTest = await Dotnet(
                [
                    "test", project, "--logger", "trx", "--results-directory", results,
                    .. coverage is null ? [] : new[] { "--collect", $"XPlat Code Coverage;Format=json;Include=[{coverage}]*" },
                    .. arguments
                ], ct, workingDirectory, hangTimeout);
            return new TestProcess(runner, TrxLogger, vsTest.ExitCode, vsTest.Output, vsTest.Span, vsTest.Hung);
        }

        var (report, reported) = await TrxReport(["test", "--project", project, .. arguments], workingDirectory, ct);
        var test = await Dotnet(
            ["test", "--project", project, .. reported, "--no-ansi", "--results-directory", results, .. Coverlet(coverage), .. arguments],
            ct, workingDirectory, hangTimeout);
        return new TestProcess(runner, report, test.ExitCode, test.Output, test.Span, test.Hung);
    }

    private async Task<TestProcess> RunSolution(string solution, string[] arguments, string results, double? hangTimeout,
        string? coverage, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(solution))!;
        if (!SelectsTestingPlatform(directory))
            throw new McpException(
                $"ogooreck_test_run runs a solution only in the Microsoft.Testing.Platform mode, which no global.json of {directory} selects. Run each test project of the solution on its own, or select the mode with \"test\": {{ \"runner\": \"Microsoft.Testing.Platform\" }} in global.json.");

        var (report, reported) = await TrxReport(["test", "--solution", solution, .. arguments], directory, ct);
        var test = await Dotnet(
            ["test", "--solution", solution, .. reported, "--no-ansi", "--results-directory", results, .. Coverlet(coverage), .. arguments],
            ct, directory, hangTimeout);
        return new TestProcess(TestingPlatform, report, test.ExitCode, test.Output, test.Span, test.Hung);
    }

    private async Task<(string Report, string[] Arguments)> TrxReport(string[] test, string workingDirectory, CancellationToken ct)
    {
        var help = await Dotnet([.. test, "--help"], ct, workingDirectory, name: "dotnet test --help");
        var report = TestApplicationHelp.TrxReportOption(help.Output);
        return report is null ? (DotnetTestOutput, []) : (report, TestApplicationHelp.ReportArguments(report, help.Output));
    }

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

    private static string[] Coverlet(string? coverage) =>
        coverage is null ? [] : ["--coverlet", "--coverlet-output-format", "json", "--coverlet-include", $"[{coverage}]*"];

    private async Task<string> WithTestRunner(string runner, string projectDirectory, string results,
        CancellationToken ct)
    {
        var (_, version, _, _) = await Dotnet(["--version"], ct, projectDirectory);
        var directory = Directory.CreateDirectory(Path.Combine(results, "dotnet-test")).FullName;
        var test = runner == TestingPlatform ? $$""", "test": { "runner": "{{TestingPlatform}}" }""" : "";
        await File.WriteAllTextAsync(Path.Combine(directory, "global.json"),
            $$"""{ "sdk": { "version": "{{version[0]}}", "rollForward": "disable" }{{test}} }""", ct);
        return directory;
    }

    private async Task<(string Runner, string ProjectDirectory)> RunnerOf(string project, CancellationToken ct)
    {
        var (exitCode, output, _, _) = await Dotnet(
            ["msbuild", project, "-getProperty:IsTestingPlatformApplication", "-getProperty:MSBuildProjectDirectory"], ct);
        if (exitCode != 0)
            throw new McpException($"Cannot read the test runner of {project}: {string.Join('\n', output.TakeLast(10))}");
        var properties = JsonDocument.Parse(string.Join('\n', output)).RootElement.GetProperty("Properties");
        return (properties.GetProperty("IsTestingPlatformApplication").GetString() == "true" ? TestingPlatform : VSTest,
            properties.GetProperty("MSBuildProjectDirectory").GetString()!);
    }

    private async Task<(int ExitCode, string[] Output, CollectedSpan Span, bool Hung)> Dotnet(string[] arguments,
        CancellationToken ct, string? workingDirectory = null, double? hangTimeout = null, string? name = null)
    {
        var start = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment =
            {
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = receiver.Endpoint.ToString().TrimEnd('/'),
                ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
                ["MSBUILDDISABLENODEREUSE"] = "1",
                ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
            }
        };
        start.Environment.Remove("TESTINGPLATFORM_DOTNETTEST_EXECUTIONID");
        string[] commandArguments = ["dotnet", .. arguments];
        using var activity = McpTracing.Source.StartActivity(name ?? $"dotnet {arguments[0]}")!;
        activity.SetTag("process.command_args", commandArguments);
        using var process = Process.Start(start)!;
        await using var _ = ct.Register(() => process.Kill(entireProcessTree: true));
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var errors = process.StandardError.ReadToEndAsync(ct);
        var exited = process.WaitForExitAsync(ct);
        var hung = hangTimeout is { } seconds
                   && await StoppedWhenSilent(() => process.Kill(entireProcessTree: true), exited, TimeSpan.FromSeconds(seconds), ct);
        await exited;
        var lines = ((await output) + (await errors)).Split('\n', StringSplitOptions.TrimEntries);
        activity.SetTag("process.exit.code", process.ExitCode);
        activity.Stop();
        var span = SpanOf(activity, commandArguments, process.ExitCode);
        collected.Add([span]);
        return (process.ExitCode, lines, span, hung);
    }

    internal async Task<bool> StoppedWhenSilent(Action stop, Task exited, TimeSpan limit, CancellationToken ct)
    {
        DateTimeOffset? stopAt = null;
        var seenProgress = 0;
        while (true)
        {
            var received = receiver.Received;
            var remaining = stopAt is { } at
                ? TimeSpan.FromTicks(Math.Max(0, (at - clock.GetUtcNow()).Ticks))
                : Timeout.InfiniteTimeSpan;
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var silent = Task.Delay(remaining, clock, timer.Token);
            var first = await Task.WhenAny(exited, received, silent);
            await timer.CancelAsync();
            if (first == exited)
                return false;
            if (first == silent)
            {
                ct.ThrowIfCancellationRequested();
                stop();
                return true;
            }

            var all = collected.All();
            var progress = all.Count(span => !IsWaitState(span));
            if (stopAt is null ? all.Any(span => span.Scope == "Ogooreck") : progress > seenProgress)
                stopAt = clock.GetUtcNow() + limit;
            seenProgress = progress;
        }
    }

    private static bool IsWaitState(CollectedSpan span) =>
        span.Scope == "Ogooreck" && span.Attributes.ContainsKey("ogooreck.wait.progress");

    private static CollectedSpan SpanOf(Activity activity, string[] commandArguments, int exitCode) =>
        new("Ogooreck.Mcp", "", McpTracing.Source.Name, activity.TraceId.ToHexString(), activity.SpanId.ToHexString(),
            activity.ParentSpanId.ToHexString(), activity.DisplayName, "internal", activity.StartTimeUtc,
            activity.StartTimeUtc + activity.Duration, null,
            new Dictionary<string, JsonNode>
            {
                ["process.command_args"] = new JsonArray(commandArguments.Select(argument => (JsonNode)argument).ToArray()),
                ["process.exit.code"] = exitCode.ToString(CultureInfo.InvariantCulture)
            });
}

public sealed record TestProcess(string Runner, string ResultsFrom, int ExitCode, string[] Output, CollectedSpan Span, bool Hung);
