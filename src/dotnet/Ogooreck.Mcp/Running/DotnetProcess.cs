using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Ogooreck.Mcp;

internal sealed class DotnetProcess(SpanReceiver receiver, CollectedSpans collected, TimeProvider clock)
{
    public async Task<DotnetResult> Run(string[] arguments, CancellationToken ct, string? workingDirectory = null,
        double? hangTimeout = null, string? spanName = null)
    {
        var start = CreateStartInfo(arguments, workingDirectory);
        string[] commandArguments = ["dotnet", .. arguments];
        using var activity = McpTracing.Source.StartActivity(spanName ?? $"dotnet {arguments[0]}")!;
        activity.SetTag("process.command_args", commandArguments);

        using var process = Process.Start(start)!;
        await using var _ = ct.Register(() => process.Kill(entireProcessTree: true));
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var errors = process.StandardError.ReadToEndAsync(ct);
        var exited = process.WaitForExitAsync(ct);
        var hung = hangTimeout is { } seconds
                   && await new HangWatch(receiver, collected, clock).StopWhenSilent(
                       () => process.Kill(entireProcessTree: true), exited, TimeSpan.FromSeconds(seconds), ct);
        await exited;

        var lines = ((await output) + (await errors)).Split('\n', StringSplitOptions.TrimEntries);
        activity.SetTag("process.exit.code", process.ExitCode);
        activity.Stop();
        var span = SpanOf(activity, commandArguments, process.ExitCode);
        collected.Add([span]);
        return new DotnetResult(process.ExitCode, lines, span, hung);
    }

    private ProcessStartInfo CreateStartInfo(string[] arguments, string? workingDirectory)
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
        return start;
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

internal sealed record DotnetResult(int ExitCode, string[] Output, CollectedSpan Span, bool Hung);
