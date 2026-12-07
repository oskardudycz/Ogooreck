namespace Ogooreck.API;

internal sealed class StepHandler(string traceparent, RecordedStep step, CancellationToken stepCancellation): DelegatingHandler
{
    private const string Traceparent = "traceparent";

    public HttpRequestMessage? LastRequest { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        LastRequest = request;
        request.Headers.Remove(Traceparent);
        request.Headers.TryAddWithoutValidation(Traceparent, traceparent);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stepCancellation);
        var response = await base.SendAsync(request, cancellation.Token);
        step.Add(request, response);
        return response;
    }
}
