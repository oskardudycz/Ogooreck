using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ogooreck.Mcp;

public sealed record SpanForwarding(Uri? To);

public sealed class SpanReceiver: IAsyncDisposable
{
    private static readonly HttpClient Forwarding = new();

    private readonly WebApplication app;
    private readonly CollectedSpans spans;
    private readonly Uri? forwardTo;

    private SpanReceiver(WebApplication app, CollectedSpans spans, Uri? forwardTo)
    {
        this.app = app;
        this.spans = spans;
        this.forwardTo = forwardTo;
        app.MapPost("/v1/traces", Receive);
        app.MapPost("/v1/metrics", () => Results.Bytes([], "application/x-protobuf"));
        app.Start();
        Endpoint = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses
            .Single());
    }

    private TaskCompletionSource received = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Uri Endpoint { get; }

    public Task Received => Volatile.Read(ref received).Task;

    public static SpanReceiver Start(CollectedSpans spans, Uri? forwardTo = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        return new SpanReceiver(builder.Build(), spans, forwardTo);
    }

    public ValueTask DisposeAsync() => app.DisposeAsync();

    private async Task<IResult> Receive(HttpRequest request)
    {
        using var body = new MemoryStream();
        await request.Body.CopyToAsync(body, request.HttpContext.RequestAborted);
        var export = body.ToArray();
        spans.Add(OtlpSpans.Decode(export));
        Interlocked.Exchange(ref received, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        if (forwardTo is not null)
        {
            using var forwarded = new ByteArrayContent(export);
            forwarded.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/x-protobuf");
            using var _ = await Forwarding.PostAsync(forwardTo, forwarded, request.HttpContext.RequestAborted);
        }

        return Results.Bytes([], "application/x-protobuf");
    }
}
