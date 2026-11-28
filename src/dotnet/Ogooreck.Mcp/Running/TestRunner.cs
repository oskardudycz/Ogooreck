using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace Ogooreck.Mcp;

public sealed class TestRunner(SpanReceiver receiver, CollectedSpans collected)
{
    public const string VSTest = "VSTest";
    public const string TestingPlatform = "Microsoft.Testing.Platform";

    public async Task<TestProcess> Run(string project, string[] arguments, string results, int? hangTimeout,
        string? coverage, CancellationToken ct)
    {
        if (!File.Exists(project) && !Directory.Exists(project))
            throw new McpException(
                $"No test project at {Path.GetFullPath(project)}. The path is relative to {Directory.GetCurrentDirectory()}.");

        if (Path.GetExtension(project) is ".slnx" or ".sln")
            return await RunSolution(project, arguments, results, hangTimeout, coverage, ct);

        var (runner, projectDirectory, assemblyName) = await RunnerOf(project, ct);
        if (runner == TestingPlatform && hangTimeout is not null)
            throw HangTimeoutOnTestingPlatform();
        string[] blame = hangTimeout is { } seconds
            ? ["--blame-hang-timeout", $"{seconds}s", "--blame-hang-dump-type", "none"]
            : [];
        string[] command = runner == TestingPlatform
            ? [
                "test", "--project", project, "--report-trx", "--results-directory", results, .. Coverlet(coverage),
                .. arguments
            ]
            : [
                "test", project, "--logger", "trx", "--results-directory", results, .. blame,
                .. coverage is null ? [] : new[] { "--collect", $"XPlat Code Coverage;Format=json;Include=[{coverage}]*" },
                .. arguments
            ];
        var workingDirectory = await WithTestRunner(runner, projectDirectory, results, ct);
        var started = DateTime.Now;
        var (exitCode, output) = await Dotnet(command, ct, workingDirectory);
        if (hangTimeout is not null)
            StopTestProcessesLeftAfterAbort(assemblyName, started);
        return new TestProcess(runner, exitCode, output);
    }

    private async Task<TestProcess> RunSolution(string solution, string[] arguments, string results, int? hangTimeout,
        string? coverage, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(solution))!;
        if (!SelectsTestingPlatform(directory))
            throw new McpException(
                $"ogooreck_test_run runs a solution only in the Microsoft.Testing.Platform mode, which no global.json of {directory} selects. Run each test project of the solution on its own, or select the mode with \"test\": {{ \"runner\": \"Microsoft.Testing.Platform\" }} in global.json.");
        if (hangTimeout is not null)
            throw HangTimeoutOnTestingPlatform();

        var (exitCode, output) = await Dotnet(
            ["test", "--solution", solution, "--report-trx", "--results-directory", results, .. Coverlet(coverage), .. arguments],
            ct, directory);
        return new TestProcess(TestingPlatform, exitCode, output);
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

    private static McpException HangTimeoutOnTestingPlatform() =>
        new("hangTimeout works only for VSTest projects. For a Microsoft.Testing.Platform project, reference Microsoft.Testing.Extensions.HangDump and pass [\"--hangdump\", \"--hangdump-timeout\", \"30s\"] in arguments.");

    private async Task<string> WithTestRunner(string runner, string projectDirectory, string results,
        CancellationToken ct)
    {
        var (_, version) = await Dotnet(["--version"], ct, projectDirectory);
        var directory = Directory.CreateDirectory(Path.Combine(results, "dotnet-test")).FullName;
        var test = runner == TestingPlatform ? $$""", "test": { "runner": "{{TestingPlatform}}" }""" : "";
        await File.WriteAllTextAsync(Path.Combine(directory, "global.json"),
            $$"""{ "sdk": { "version": "{{version[0]}}", "rollForward": "disable" }{{test}} }""", ct);
        return directory;
    }

    private static void StopTestProcessesLeftAfterAbort(string assemblyName, DateTime started)
    {
        foreach (var process in Process.GetProcessesByName(assemblyName))
            using (process)
                if (process.StartTime >= started)
                    process.Kill(entireProcessTree: true);
    }

    private async Task<(string Runner, string ProjectDirectory, string AssemblyName)> RunnerOf(string project,
        CancellationToken ct)
    {
        var (exitCode, output) = await Dotnet(
        [
            "msbuild", project, "-getProperty:IsTestingPlatformApplication", "-getProperty:MSBuildProjectDirectory",
            "-getProperty:AssemblyName"
        ], ct);
        if (exitCode != 0)
            throw new McpException($"Cannot read the test runner of {project}: {string.Join('\n', output.TakeLast(10))}");
        var properties = JsonDocument.Parse(string.Join('\n', output)).RootElement.GetProperty("Properties");
        return (properties.GetProperty("IsTestingPlatformApplication").GetString() == "true" ? TestingPlatform : VSTest,
            properties.GetProperty("MSBuildProjectDirectory").GetString()!,
            properties.GetProperty("AssemblyName").GetString()!);
    }

    private async Task<(int ExitCode, string[] Output)> Dotnet(string[] arguments, CancellationToken ct,
        string? workingDirectory = null)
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
        string[] commandArguments = ["dotnet", .. arguments];
        using var activity = McpTracing.Source.StartActivity($"dotnet {arguments[0]}")!;
        activity.SetTag("process.command_args", commandArguments);
        using var process = Process.Start(start)!;
        await using var _ = ct.Register(() => process.Kill(entireProcessTree: true));
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var errors = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        var lines = ((await output) + (await errors)).Split('\n', StringSplitOptions.TrimEntries);
        activity.SetTag("process.exit.code", process.ExitCode);
        activity.Stop();
        collected.Add([SpanOf(activity, commandArguments, process.ExitCode)]);
        return (process.ExitCode, lines);
    }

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

public sealed record TestProcess(string Runner, int ExitCode, string[] Output);
