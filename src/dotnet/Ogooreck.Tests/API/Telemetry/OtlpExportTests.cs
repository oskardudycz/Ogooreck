using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Ogooreck.API;
using Xunit;

namespace Ogooreck.Tests.API.Telemetry;

public class OtlpExportTests
{
    private readonly ActivitySource source = new($"Ogooreck.Tests.{Guid.NewGuid():N}");

    [Fact]
    public async Task RunningWithAnOtlpEndpoint_ExportsEverySpanAndOgooreckMetricsOnExit()
    {
        await using var collector = OtlpReceiver.Start(new OtlpReceiverOptions { ForwardTo = null });
        var (spans, measurements) = Attached(collector);

        var exit = Started(("OTEL_EXPORTER_OTLP_ENDPOINT", collector.Endpoint.ToString().TrimEnd('/')));
        Record();
        exit!(null, EventArgs.Empty);

        Assert.Contains(spans.Items(), span => span.Name == source.Name);
        Assert.Contains(measurements.Items(), measurement => measurement.Instrument == "ogooreck.step.duration");
    }

    [Fact]
    public async Task RunningWithOnlyTracesAndMetricsEndpoints_ExportsEverySpanAndOgooreckMetricsOnExit()
    {
        await using var collector = OtlpReceiver.Start(new OtlpReceiverOptions { ForwardTo = null });
        var (spans, measurements) = Attached(collector);
        var endpoint = collector.Endpoint.ToString().TrimEnd('/');

        var exit = Started(("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT", $"{endpoint}/v1/traces"),
            ("OTEL_EXPORTER_OTLP_METRICS_ENDPOINT", $"{endpoint}/v1/metrics"));
        Record();
        exit!(null, EventArgs.Empty);

        Assert.Contains(spans.Items(), span => span.Name == source.Name);
        Assert.Contains(measurements.Items(), measurement => measurement.Instrument == "ogooreck.step.duration");
    }

    [Fact]
    public void RunningWithoutAnOtlpEndpoint_ExportsNothing() =>
        Assert.Null(Started());

    [Fact]
    public void RunningWithExportTurnedOff_ExportsNothing() =>
        Assert.Null(Started(("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:4318"), ("OGOORECK_OTLP_EXPORT", "false")));

    [Fact]
    public void ExportingThroughOgooreck_TurnsTheAppsOwnExportOff() =>
        Assert.Equal("true", OtlpExport.AppSdkDisabled(Configuration(("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:4318"))));

    [Fact]
    public void RunningWithoutOgooreckExport_KeepsTheAppsOwnExportSetting() =>
        Assert.Equal("true", OtlpExport.AppSdkDisabled(Configuration(("OTEL_SDK_DISABLED", "true"))));

    [Fact]
    public void RunningWithoutOgooreckExportOrAnAppSetting_LeavesTheAppsExportOn() =>
        Assert.Equal("false", OtlpExport.AppSdkDisabled(Configuration()));

    [Fact]
    public void ExportingOverHttp_ForwardsToTheTestsEndpoint() =>
        Assert.Equal(new Uri("http://127.0.0.1:4318"), OtlpExport.ForwardTo(Configuration(
            ("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:4318"), ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"))));

    [Fact]
    public void ExportingOverGrpc_ForwardsNowhere() =>
        Assert.Null(OtlpExport.ForwardTo(Configuration(("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:4317"))));

    [Fact]
    public void ExportingToOnlyATracesEndpoint_ForwardsNowhere() =>
        Assert.Null(OtlpExport.ForwardTo(Configuration(
            ("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT", "http://127.0.0.1:4318/v1/traces"), ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"))));

    [Fact]
    public void ExportingWithAnEmptyEndpointBesideATracesEndpoint_ForwardsNowhere() =>
        Assert.Null(OtlpExport.ForwardTo(Configuration(("OTEL_EXPORTER_OTLP_ENDPOINT", ""),
            ("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT", "http://127.0.0.1:4318/v1/traces"), ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"))));

    [Fact]
    public void RunningWithExportTurnedOff_ForwardsNowhere() =>
        Assert.Null(OtlpExport.ForwardTo(Configuration(("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:4318"),
            ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"), ("OGOORECK_OTLP_EXPORT", "false"))));

    private static IConfiguration Configuration(params (string Key, string Value)[] variables) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(variables.Select(variable => new KeyValuePair<string, string?>(variable.Key, variable.Value)))
            .Build();

    private static EventHandler? Started(params (string Key, string Value)[] variables)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(variables.Select(variable => new KeyValuePair<string, string?>(variable.Key, variable.Value))
                .Append(new("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf")))
            .Build();
        EventHandler? exit = null;
        OtlpExport.Start(configuration, handler => exit = handler);
        return exit;
    }

    private void Record()
    {
        source.StartActivity(source.Name)!.Dispose();
        Diagnostics.Steps.Record(1);
    }

    private static (Recorded<RecordedSpan> Spans, Recorded<RecordedMeasurement> Measurements) Attached(OtlpReceiver receiver)
    {
        var (spans, measurements) = (new Recorded<RecordedSpan>(), new Recorded<RecordedMeasurement>());
        receiver.Attach(spans, measurements);
        return (spans, measurements);
    }
}
