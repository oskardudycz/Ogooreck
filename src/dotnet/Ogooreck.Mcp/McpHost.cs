using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Extensions.Tasks;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Ogooreck.Mcp;

internal static class McpHost
{
    private const int TaskPollIntervalMs = 50;

    private const string ServerInstructions = """
        Runs .NET tests and explains them with the OpenTelemetry spans of the tests, Ogooreck and the tested app.
        Start with ogooreck_test_run on a test project, or on a solution to run all its test projects in one call. Pass arguments, such as a filter, to run only the tests you need. It returns the status, the test counts, the target frameworks the tests ran on, the slowest tests with how much of each its spans cover, build errors, errors the runner reported outside the tests, such as a fixture whose cleanup failed, and each failed test with its message, the file and line of its Ogooreck When step and the span id of its run.
        Then call ogooreck_test_spans to see the span tree of a test, ogooreck_scenario_diagram to draw a test's steps and the messages they caused, ogooreck_find_spans to search the spans by name, error or attribute, ogooreck_concurrent_spans to see what else ran during a span, picked by name or by the span id of a failed run or a found span, for races between tests, ogooreck_slowest_steps to see which Given/When/Then steps, catch-ups, app starts and expectations took longest, ogooreck_critical_path to see what the time of the run, or of a slow test, went on, with the time that no span covers, such as a build or waiting for a lock, or ogooreck_export_spans to save all spans to a JSON file. Each ogooreck_test_run also saves the spans of its run to a JSON file of its own, named in SpansFile, which ogooreck_import_spans reads back to return to that run.
        To read the spans of a CI run, call ogooreck_import_spans with the file that the CI run's OpenTelemetry Collector wrote; the other tools then read those spans.
        For a flaky test, pass repeat or repeatFor to ogooreck_test_run, so it runs until the first failure, at most repeat times or for repeatFor seconds, and repeatUntil to stop only at a failure that matches. Every tool can run as a background task when the client asks for one. For a hanging test, pass hangTimeout, for example 0.5, so the run is stopped once its tests have sent no span for that many seconds after their first Ogooreck span, on VSTest and Microsoft.Testing.Platform alike, and names the test that was running and the Ogooreck spans whose parent never ended. To find code no test reaches, pass coverage with the library name, for example "Ogooreck", and the run returns the library's uncovered lines and partly covered branches; or pass "--coverlet" in arguments, so each test project collects the coverage its own coverlet settings configure, and the run returns the coverage of every library in its reports; coverageFiles, coverageTop and coverageSort narrow and order them.
        Ogooreck exports the spans of a test project over OTLP by itself when OTEL_EXPORTER_OTLP_ENDPOINT is set; ogooreck_test_run sets it. Ogooreck then listens to every ActivitySource, so if a test passes here but fails in CI, run it with plain dotnet test too.
        """;

    public static Task Run() =>
        Build(TimeProvider.System, ForwardEndpoint(), mcp => mcp.WithStdioServerTransport()).RunAsync();

    internal static IHost Build(TimeProvider clock, Uri? forwardTo, Action<IMcpServerBuilder> transport)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Services.AddSingleton(clock);
        builder.Services.AddSingleton(new CollectedSpans());
        builder.Services.AddSingleton(new SpanForwarding(forwardTo));
        builder.Services.AddSingleton<SourceFiles>();
        if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            builder.Services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService("Ogooreck.Mcp"))
                .WithTracing(tracing => tracing
                    .AddSource(McpTracing.Source.Name, "Experimental.ModelContextProtocol")
                    .AddOtlpExporter(options => options.ExportProcessorType = ExportProcessorType.Simple));
        var mcp = builder.Services
            .AddMcpServer(options => options.ServerInstructions = ServerInstructions)
            .WithToolsFromAssembly(serializerOptions: new JsonSerializerOptions(McpJsonUtilities.DefaultOptions)
            {
                DefaultIgnoreCondition = JsonIgnoreCondition.Never
            })
            .WithTasks(new InMemoryMcpTaskStore { DefaultPollIntervalMs = TaskPollIntervalMs });
        transport(mcp);
        return builder.Build();
    }

    private static Uri? ForwardEndpoint() =>
        Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT") is { Length: > 0 } endpoint
            ? new Uri($"{endpoint.TrimEnd('/')}/v1/traces")
            : null;
}
