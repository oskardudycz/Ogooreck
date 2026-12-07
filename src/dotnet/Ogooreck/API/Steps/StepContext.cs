using System.Net;
using System.Text.Json;
using Microsoft.Net.Http.Headers;
using Ogooreck.Assertions;

namespace Ogooreck.API;

/// <summary>What a step can read from the steps that ran before it.</summary>
public sealed class StepContext
{
    private readonly TimeProvider clock;

    internal StepContext(IReadOnlyList<HttpResponseMessage> responses, IReadOnlyList<RecordedStep> steps, string step, string traceparent,
        Func<PublishRequest, CancellationToken, Task>? publishing,
        Func<AppendToStreamRequest, CancellationToken, Task>? appending, JsonSerializerOptions json, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        Responses = responses;
        Steps = steps;
        this.clock = clock;
        Json = json;
        Step = step;
        Traceparent = traceparent;
        Publishing = publishing;
        AppendingToStream = appending;
        CancellationToken = cancellationToken;
    }

    internal string Step { get; }

    internal JsonSerializerOptions Json { get; }

    internal Func<PublishRequest, CancellationToken, Task>? Publishing { get; }

    internal Func<AppendToStreamRequest, CancellationToken, Task>? AppendingToStream { get; }

    /// <summary>The step's W3C <c>traceparent</c>, with a trace id unique to this step. Pass it to the app so its messages are attributed to the step.</summary>
    /// <example>
    /// <code>
    /// Action(ctx =&gt; { Items.Add(new Observed(message, ctx.Traceparent)); return Task.CompletedTask; })
    /// </code>
    /// </example>
    public string Traceparent { get; }

    /// <summary>The responses of the earlier steps, in step order.</summary>
    /// <example>
    /// <code>
    /// Request((client, ctx) =&gt; client.GetAsync(ctx.Responses[0].Headers.Location, ct))
    /// </code>
    /// </example>
    public IReadOnlyList<HttpResponseMessage> Responses { get; }

    /// <summary>The earlier steps, in step order, with every request each sent and the messages and events it caused. In Then, the When step is the last one.</summary>
    /// <example>
    /// <code>
    /// Get(ctx =&gt; ctx.Steps[0].Requests[0].Response.Headers.Location!.OriginalString)
    /// </code>
    /// </example>
    public IReadOnlyList<RecordedStep> Steps { get; }

    /// <summary>The response of the latest earlier step that sent a request, the last of <see cref="Responses"/>. In Then, it is the When step's response.</summary>
    /// <example>
    /// <code>
    /// Get(ctx =&gt; ctx.LastResponse.Headers.Location!.OriginalString)
    /// </code>
    /// </example>
    public HttpResponseMessage LastResponse =>
        Responses.Count > 0
            ? Responses[^1]
            : throw new AssertionException($"{Step}: no earlier step has a response, so there is no last response.");

    /// <summary>
    /// The responses to the earlier requests with <paramref name="method"/> and <paramref name="path"/>, in the order their responses arrived, counting every request of every earlier step, each attempt of <c>Eventually</c> included. In Then, the When step's requests count too.
    /// Reach for it to read a response by its request rather than by its step's position, with <c>First()</c>, <c>Last()</c>, <c>Single()</c> or an index, each failing with a message that lists the requests sent.
    /// </summary>
    /// <param name="method">The request's method.</param>
    /// <param name="path">The request's path, without the query string, such as <c>/carts/42/checkout</c>.</param>
    /// <example>
    /// <code>
    /// Get(ctx =&gt; ctx.ResponsesOf(HttpMethod.Post, $"/carts/{cartId}/checkout").Single().Headers.Location!.OriginalString)
    /// </code>
    /// </example>
    public RecordedResponses ResponsesOf(HttpMethod method, string path)
    {
        var sent = Steps.SelectMany(step => step.Requests.Select(one => (one.Request, one.Response, Description:
            $"{ApiSpecification.Describe(one.Response.StatusCode)} from {ApiSpecification.Describe(one.Request)} ({step.Phase})"))).ToArray();
        return new RecordedResponses(Step, $"{method} {path}",
            [.. sent.Where(one => one.Request.Method == method && one.Request.RequestUri!.AbsolutePath == path).Select(one => (one.Response, one.Description))],
            [.. sent.Select(one => one.Description)]);
    }

    /// <summary>
    /// The cookies that the earlier responses set, as a browser holds them now: a cookie is kept per name, domain and path, the last <c>Set-Cookie</c> of one wins, a deleted or expired cookie is gone, and a cookie for another site's domain is left out.
    /// Expiry follows the specification's clock, so moving the clock past a cookie's <c>Max-Age</c> or <c>Expires</c> expires it.
    /// A step sends the ones that match its URL, as a browser does, with <see cref="RequestOptions.SendCookies"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// Get(ctx =&gt; $"/carts/{ctx.Cookies["cart"]!.Value}")
    /// </code>
    /// </example>
    public CookieCollection Cookies => CookieJar().GetAllCookies();

    internal string CookieHeader(Uri requestUri) => CookieJar().GetCookieHeader(requestUri);

    private CookieContainer CookieJar()
    {
        var now = clock.GetUtcNow();
        var jar = new CookieContainer();
        foreach (var (requestUri, response, received) in Steps.SelectMany(step => step.Received))
            foreach (var cookie in SetCookieHeaderValue.ParseList(response.Headers.TryGetValues("Set-Cookie", out var setCookies) ? [.. setCookies] : []))
            {
                var expired = (cookie.MaxAge is { } maxAge ? received + maxAge : cookie.Expires) <= now;
                cookie.MaxAge = null;
                cookie.Expires = expired ? DateTimeOffset.UnixEpoch : null;
                try
                {
                    jar.SetCookies(requestUri, cookie.ToString());
                }
                catch (CookieException)
                {
                }
            }
        return jar;
    }

    /// <summary>The token given to <c>Then</c>. A step that waits should stop when it is cancelled.</summary>
    /// <example>
    /// <code>
    /// Action(ctx =&gt; Task.Delay(TimeSpan.FromSeconds(1), ctx.CancellationToken))
    /// </code>
    /// </example>
    public CancellationToken CancellationToken { get; }

    /// <summary>The id from the <c>Location</c> header of the first earlier <c>201 Created</c> response.</summary>
    /// <example>
    /// <code>
    /// Request((client, ctx) =&gt; client.GetAsync($"/carts/{ctx.CreatedId()}", ct))
    /// </code>
    /// </example>
    public string CreatedId() => CreatedId<string>();

    /// <summary>The id from the <c>Location</c> header of the first earlier <c>201 Created</c> response, converted to <typeparamref name="T"/>.</summary>
    /// <example>
    /// <code>
    /// Request((client, ctx) =&gt; client.GetAsync($"/api/products/{ctx.CreatedId&lt;Guid&gt;()}", ct))
    /// </code>
    /// </example>
    public T CreatedId<T>()
    {
        var index = Responses.ToList().FindIndex(response => response.StatusCode == HttpStatusCode.Created);
        if (index < 0)
            throw new AssertionException(
                $"{Step}: no created response was found among the {Responses.Count} earlier response{(Responses.Count == 1 ? "" : "s")}, so there is no created id. Earlier responses: {string.Join("; ", Responses.Select(Describe))}.");

        var created = Responses[index];
        var location = created.Headers.Location?.OriginalString
                       ?? throw new AssertionException(
                           $"{Step}: the first 201 Created response ({Describe(created, index)}) has no Location header, so there is no created id.");
        try
        {
            return created.GetCreatedId<T>();
        }
        catch (Exception exception)
        {
            throw new AssertionException(
                $"{Step}: the first 201 Created response ({Describe(created, index)}) has Location <{location}>, whose id can't be read as {typeof(T).Name}: {exception.Message}",
                exception);
        }
    }

    private static string Describe(HttpResponseMessage response, int index) =>
        $"response {index + 1}: {ApiSpecification.Describe(response.StatusCode)} from {ApiSpecification.Describe(response.RequestMessage)}";
}
