using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;

namespace Ogooreck.Mcp.Tests.Running;

public class ForwardingTestRunTests
{
    [Fact]
    public async Task TestRun_ForwardsTheSpansOfTheTests_ToTheEndpointTheServerWasStartedWith()
    {
        using var endpoint = new OtlpEndpoint();
        await using var server = new McpServer
        {
            Environment = new()
            {
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint.Address,
                ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf"
            }
        };
        await server.InitializeAsync();

        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~RespondsWithCreated"]);

        Assert.Equal(new TestCounts(1, 1, 0, 0), run.Tests);
        Assert.Contains(endpoint.Traces, export => export.Contains("Ogooreck Given/When/Then"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task TestRun_OnAServerStartedWithoutAnEndpoint_CollectsTheSpansOfTheTests(string? endpoint)
    {
        await using var server = new McpServer { Environment = new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint } };
        await server.InitializeAsync();

        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~RespondsWithCreated"]);

        Assert.Equal(new TestCounts(1, 1, 0, 0), run.Tests);
        Assert.Contains(await server.TestRunSpans(), span => span.Name == "Ogooreck Given/When/Then");
    }

    private sealed class OtlpEndpoint: IDisposable
    {
        private readonly HttpListener listener = new();
        private readonly ConcurrentQueue<string> traces = new();

        public OtlpEndpoint()
        {
            Address = $"http://127.0.0.1:{FreePort()}";
            listener.Prefixes.Add($"{Address}/");
            listener.Start();
            _ = Receive();
        }

        public string Address { get; }

        public IEnumerable<string> Traces => traces;

        public void Dispose() => listener.Close();

        private async Task Receive()
        {
            while (listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync();
                }
                catch (HttpListenerException)
                {
                    return;
                }

                using var body = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(body);
                if (context.Request.Url!.AbsolutePath == "/v1/traces")
                    traces.Enqueue(Encoding.UTF8.GetString(body.ToArray()));
                context.Response.ContentType = "application/x-protobuf";
                context.Response.Close();
            }
        }

        private static int FreePort()
        {
            using var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            return ((IPEndPoint)socket.LocalEndpoint).Port;
        }
    }
}
