using System.Collections;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Ogooreck.Assertions;

namespace Ogooreck.API;

/// <summary>
/// The step and expectation factories for API specifications. Import them with <c>using static Ogooreck.API.ApiSpecification;</c>.
/// </summary>
public partial class ApiSpecification
{
    /// <summary>Creates an in-process specification for <see cref="Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory{TEntryPoint}"/> with all defaults.</summary>
    /// <example>
    /// <code>
    /// await using var api = ApiSpecification.For&lt;Program&gt;();
    /// </code>
    /// </example>
    public static ApiSpecification<TProgram> For<TProgram>() where TProgram : class => new();

    /// <summary>Creates an in-process specification whose app is customized by <paramref name="host"/>, for example with <c>WithWebHostBuilder</c>.</summary>
    /// <example>
    /// <code>
    /// await using var api = ApiSpecification.For&lt;Program&gt;(factory =&gt; factory.WithWebHostBuilder(builder =&gt;
    ///     builder.ConfigureTestServices(services =&gt; services.AddSingleton&lt;TimeProvider&gt;(clock))));
    /// </code>
    /// </example>
    public static ApiSpecification<TProgram> For<TProgram>(
        Func<Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<TProgram>, Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<TProgram>> host)
        where TProgram : class => new(host);

    /// <summary>Joins a named group of steps with more steps into a new array.</summary>
    /// <example>
    /// <code>
    /// static readonly TestStep[] paidOrder = Scenario(placedOrder, Pay(orderId));
    /// </code>
    /// </example>
    public static TestStep[] Scenario(TestStep[] scenario, params TestStep[] more) => [.. scenario, .. more];

    /// <summary>An HTTP request sent with the specification's client.</summary>
    /// <example>
    /// <code>
    /// Request(client =&gt; client.PostAsync($"/carts/{cartId}/orders", null))
    /// </code>
    /// </example>
    public static TestStep Request(Func<HttpClient, Task<HttpResponseMessage>> send) =>
        new RequestStep((client, _) => send(client));

    /// <summary>An HTTP request that can read the responses of the earlier steps.</summary>
    /// <example>
    /// <code>
    /// Request((client, ctx) =&gt; client.GetAsync($"/api/products/{ctx.CreatedId&lt;Guid&gt;()}"))
    /// </code>
    /// </example>
    public static TestStep Request(Func<HttpClient, StepContext, Task<HttpResponseMessage>> send) =>
        new RequestStep(send);

    /// <summary>A <c>GET</c> request to <paramref name="path"/>.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(AddProduct(cartId, "socks")).When(Get("/carts", new() { Query = new { product = "socks" } }))
    /// </code>
    /// </example>
    public static TestStep Get(string path, RequestOptions? options = null) => Get(_ => path, options);

    /// <summary>A <c>GET</c> request to the path that <paramref name="path"/> builds from the earlier steps.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Get(ctx =&gt; $"/carts/{ctx.CreatedId()}"))
    /// </code>
    /// </example>
    public static TestStep Get(Func<StepContext, string> path, RequestOptions? options = null) =>
        Send(HttpMethod.Get, path, null, options);

    /// <summary>A <c>HEAD</c> request to <paramref name="path"/>.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(AddProduct(cartId, "socks")).When(Head("/carts", new() { Query = new { product = "socks" } }))
    /// </code>
    /// </example>
    public static TestStep Head(string path, RequestOptions? options = null) => Head(_ => path, options);

    /// <summary>A <c>HEAD</c> request to the path that <paramref name="path"/> builds from the earlier steps.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Head(ctx =&gt; $"/carts/{ctx.CreatedId()}"))
    /// </code>
    /// </example>
    public static TestStep Head(Func<StepContext, string> path, RequestOptions? options = null) =>
        Send(HttpMethod.Head, path, null, options);

    /// <summary>A <c>DELETE</c> request to <paramref name="path"/>.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(AddProduct(cartId, "socks")).When(Delete("/carts", new() { Query = new { product = "socks" } }))
    /// </code>
    /// </example>
    public static TestStep Delete(string path, RequestOptions? options = null) => Delete(_ => path, options);

    /// <summary>A <c>DELETE</c> request to the path that <paramref name="path"/> builds from the earlier steps.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Delete(ctx =&gt; $"/carts/{ctx.CreatedId()}"))
    /// </code>
    /// </example>
    public static TestStep Delete(Func<StepContext, string> path, RequestOptions? options = null) =>
        Send(HttpMethod.Delete, path, null, options);

    /// <summary>A <c>POST</c> request to <paramref name="path"/>, with <paramref name="body"/> as JSON, or without a body.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="body">The body, sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form; without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Post($"/carts/{cartId}", new AddProductRequest("socks"), new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Post(string path, object? body = null, RequestOptions? options = null) => Post(_ => path, body, options);

    /// <summary>A <c>POST</c> request to <paramref name="path"/> without a body.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Post($"/carts/{cartId}", new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Post(string path, RequestOptions options) => Post(_ => path, null, options);

    /// <summary>A <c>POST</c> request to the path that <paramref name="path"/> builds from the earlier steps, with <paramref name="body"/> as JSON, or without a body.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="body">The body, sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form; without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Post(ctx =&gt; $"/carts/{ctx.CreatedId()}", new AddProductRequest("socks")))
    /// </code>
    /// </example>
    public static TestStep Post(Func<StepContext, string> path, object? body = null, RequestOptions? options = null) =>
        Send(HttpMethod.Post, path, _ => body, options);

    /// <summary>A <c>POST</c> request without a body to the path that <paramref name="path"/> builds from the earlier steps.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Post(ctx =&gt; $"/carts/{ctx.CreatedId()}", new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Post(Func<StepContext, string> path, RequestOptions options) => Post(path, null, options);

    /// <summary>A <c>POST</c> request to the path that <paramref name="path"/> builds from the earlier steps, with the body that <paramref name="body"/> builds from them as JSON.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="body">Builds the body from the earlier steps when the request is sent, for example a command that carries a server-generated id; sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form. Without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/incidents")).When(Post(ctx =&gt; $"/incidents/{ctx.CreatedId()}/resolve", ctx =&gt; new ResolveIncident(ctx.CreatedId&lt;Guid&gt;())))
    /// </code>
    /// </example>
    public static TestStep Post(Func<StepContext, string> path, Func<StepContext, object>? body, RequestOptions? options = null) =>
        Send(HttpMethod.Post, path, body, options);

    /// <summary>A <c>PUT</c> request to <paramref name="path"/>, with <paramref name="body"/> as JSON, or without a body.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="body">The body, sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form; without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Put($"/carts/{cartId}", new AddProductRequest("socks"), new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Put(string path, object? body = null, RequestOptions? options = null) => Put(_ => path, body, options);

    /// <summary>A <c>PUT</c> request to <paramref name="path"/> without a body.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Put($"/carts/{cartId}", new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Put(string path, RequestOptions options) => Put(_ => path, null, options);

    /// <summary>A <c>PUT</c> request to the path that <paramref name="path"/> builds from the earlier steps, with <paramref name="body"/> as JSON, or without a body.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="body">The body, sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form; without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Put(ctx =&gt; $"/carts/{ctx.CreatedId()}", new AddProductRequest("socks")))
    /// </code>
    /// </example>
    public static TestStep Put(Func<StepContext, string> path, object? body = null, RequestOptions? options = null) =>
        Send(HttpMethod.Put, path, _ => body, options);

    /// <summary>A <c>PUT</c> request without a body to the path that <paramref name="path"/> builds from the earlier steps.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Put(ctx =&gt; $"/carts/{ctx.CreatedId()}", new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Put(Func<StepContext, string> path, RequestOptions options) => Put(path, null, options);

    /// <summary>A <c>PUT</c> request to the path that <paramref name="path"/> builds from the earlier steps, with the body that <paramref name="body"/> builds from them as JSON.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="body">Builds the body from the earlier steps when the request is sent, for example a command that carries a server-generated id; sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form. Without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/incidents")).When(Put(ctx =&gt; $"/incidents/{ctx.CreatedId()}/resolve", ctx =&gt; new ResolveIncident(ctx.CreatedId&lt;Guid&gt;())))
    /// </code>
    /// </example>
    public static TestStep Put(Func<StepContext, string> path, Func<StepContext, object>? body, RequestOptions? options = null) =>
        Send(HttpMethod.Put, path, body, options);

    /// <summary>A <c>PATCH</c> request to <paramref name="path"/>, with <paramref name="body"/> as JSON, or without a body.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="body">The body, sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form; without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Patch($"/carts/{cartId}", new AddProductRequest("socks"), new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Patch(string path, object? body = null, RequestOptions? options = null) => Patch(_ => path, body, options);

    /// <summary>A <c>PATCH</c> request to <paramref name="path"/> without a body.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Patch($"/carts/{cartId}", new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Patch(string path, RequestOptions options) => Patch(_ => path, null, options);

    /// <summary>A <c>PATCH</c> request to the path that <paramref name="path"/> builds from the earlier steps, with <paramref name="body"/> as JSON, or without a body.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="body">The body, sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form; without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Patch(ctx =&gt; $"/carts/{ctx.CreatedId()}", new AddProductRequest("socks")))
    /// </code>
    /// </example>
    public static TestStep Patch(Func<StepContext, string> path, object? body = null, RequestOptions? options = null) =>
        Send(HttpMethod.Patch, path, _ => body, options);

    /// <summary>A <c>PATCH</c> request without a body to the path that <paramref name="path"/> builds from the earlier steps.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Patch(ctx =&gt; $"/carts/{ctx.CreatedId()}", new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Patch(Func<StepContext, string> path, RequestOptions options) => Patch(path, null, options);

    /// <summary>A <c>PATCH</c> request to the path that <paramref name="path"/> builds from the earlier steps, with the body that <paramref name="body"/> builds from them as JSON.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="body">Builds the body from the earlier steps when the request is sent, for example a command that carries a server-generated id; sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form. Without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/incidents")).When(Patch(ctx =&gt; $"/incidents/{ctx.CreatedId()}/resolve", ctx =&gt; new ResolveIncident(ctx.CreatedId&lt;Guid&gt;())))
    /// </code>
    /// </example>
    public static TestStep Patch(Func<StepContext, string> path, Func<StepContext, object>? body, RequestOptions? options = null) =>
        Send(HttpMethod.Patch, path, body, options);

    /// <summary>An HTTP <c>QUERY</c> request to <paramref name="path"/>: a safe read whose query goes in <paramref name="body"/>, as JSON, or without a body.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="body">The body, sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form; without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Query($"/carts/{cartId}", new AddProductRequest("socks"), new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Query(string path, object? body = null, RequestOptions? options = null) => Query(_ => path, body, options);

    /// <summary>A <c>QUERY</c> request to <paramref name="path"/> without a body.</summary>
    /// <param name="path">The path, relative to the app.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Query($"/carts/{cartId}", new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Query(string path, RequestOptions options) => Query(_ => path, null, options);

    /// <summary>A <c>QUERY</c> request to the path that <paramref name="path"/> builds from the earlier steps, with <paramref name="body"/> as JSON, or without a body.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="body">The body, sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form; without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Query(ctx =&gt; $"/carts/{ctx.CreatedId()}", new AddProductRequest("socks")))
    /// </code>
    /// </example>
    public static TestStep Query(Func<StepContext, string> path, object? body = null, RequestOptions? options = null) =>
        Send(HttpMethod.Query, path, _ => body, options);

    /// <summary>A <c>QUERY</c> request without a body to the path that <paramref name="path"/> builds from the earlier steps.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/carts")).When(Query(ctx =&gt; $"/carts/{ctx.CreatedId()}", new() { Headers = [("If-Match", etag)] }))
    /// </code>
    /// </example>
    public static TestStep Query(Func<StepContext, string> path, RequestOptions options) => Query(path, null, options);

    /// <summary>A <c>QUERY</c> request to the path that <paramref name="path"/> builds from the earlier steps, with the body that <paramref name="body"/> builds from them as JSON.</summary>
    /// <param name="path">Builds the path from the earlier steps, for example from a server-generated id.</param>
    /// <param name="body">Builds the body from the earlier steps when the request is sent, for example a command that carries a server-generated id; sent as JSON serialized with the specification's JSON options, or as it is when it's an <see cref="HttpContent"/>, such as <see cref="FormUrlEncodedContent"/> for a form. Without it, the request has no body.</param>
    /// <param name="options">The query parameters, headers and changes to the request, all optional.</param>
    /// <example>
    /// <code>
    /// api.Given(Post("/customers")).When(Query(ctx =&gt; $"/customers/{ctx.CreatedId()}/incidents", ctx =&gt; new IncidentsFilter(ctx.CreatedId&lt;Guid&gt;(), "Pending")))
    /// </code>
    /// </example>
    public static TestStep Query(Func<StepContext, string> path, Func<StepContext, object>? body, RequestOptions? options = null) =>
        Send(HttpMethod.Query, path, body, options);

    private static TestStep Send(HttpMethod method, Func<StepContext, string> path, Func<StepContext, object?>? buildBody, RequestOptions? options) =>
        new RequestStep((client, ctx) =>
        {
            var body = buildBody?.Invoke(ctx);
            var request = new HttpRequestMessage(method, WithQuery(path(ctx), options?.Query))
            {
                Content = body switch
                {
                    null => null,
                    HttpContent content => content,
                    _ => JsonContent.Create(body, body.GetType(), options: ctx.Json)
                }
            };
            foreach (var (name, value) in options?.Headers ?? [])
                AddHeader(request, name, value);
            if (options?.SendCookies == true && ctx.CookieHeader(new Uri(client.BaseAddress!, request.RequestUri!)) is { Length: > 0 } cookies)
                request.Headers.TryAddWithoutValidation("Cookie", cookies);
            options?.Configure?.Invoke(request, ctx);
            return client.SendAsync(request, ctx.CancellationToken);
        });

    private static void AddHeader(HttpRequestMessage request, string name, string value)
    {
        if (request.Headers.TryAddWithoutValidation(name, value))
            return;

        if (request.Content is null)
            throw new ArgumentException(
                $"Header {name} describes a request body, but the {request.Method} request to {request.RequestUri} has no body.", nameof(name));

        request.Content.Headers.Remove(name);
        request.Content.Headers.TryAddWithoutValidation(name, value);
    }

    private static string WithQuery(string path, object? query)
    {
        var parameters = QueryParameters(query)
            .Where(parameter => parameter.Value is not null)
            .Select(parameter => $"{Uri.EscapeDataString(parameter.Name)}={Uri.EscapeDataString(parameter.Value!)}")
            .ToArray();

        return parameters.Length == 0 ? path : $"{path}{(path.Contains('?') ? '&' : '?')}{string.Join('&', parameters)}";
    }

    private static IEnumerable<(string Name, string? Value)> QueryParameters(object? query) =>
        query switch
        {
            null => [],
            IDictionary dictionary => dictionary.Keys.Cast<object>()
                .SelectMany(key => QueryValues(Convert.ToString(key, CultureInfo.InvariantCulture)!, dictionary[key])),
            _ => query.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .SelectMany(property => QueryValues(property.Name, property.GetValue(query)))
        };

    private static IEnumerable<(string Name, string? Value)> QueryValues(string name, object? value) =>
        value is IEnumerable values and not string
            ? values.Cast<object?>().Select(item => (name, QueryValue(item)))
            : [(name, QueryValue(value))];

    private static string? QueryValue(object? value) =>
        value switch
        {
            null => null,
            bool flag => flag ? "true" : "false",
            DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("O", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString()
        };

    /// <summary>A Given request that is allowed to fail.</summary>
    /// <example>
    /// <code>
    /// api.Given(Attempt(GetCart(cartId))).When(CreateCart())
    /// </code>
    /// </example>
    public static TestStep Attempt(TestStep request) => new AttemptStep(request);

    /// <summary>
    /// A step that runs without waiting for catch-ups afterwards, so the next step can run while the app's reaction is still in flight.
    /// </summary>
    /// <example>
    /// <code>
    /// await api.Given(WithoutCatchUp(PlaceOrder(orderId))).When(CancelOrder(orderId)).Then([ExpectResponse(OK)], ct);
    /// </code>
    /// </example>
    public static TestStep WithoutCatchUp(TestStep step) => new WithoutCatchUpStep(step);

    /// <summary>A Given or When step that runs on another app of the same test. Its catch-ups, recordings, traces and metrics count in this run, which waits until no app of the run records anything new.</summary>
    /// <example>
    /// <code>
    /// await carts.Given(On(orders, AddProduct(cartId, "socks"))).When(On(orders, CheckOut(cartId))).Then(ExpectResponse(Created));
    /// </code>
    /// </example>
    public static TestStep On<TProgram>(ApiSpecification<TProgram> app, TestStep step) where TProgram : class => new OnStep(app, step);

    /// <summary>A Given or When step that runs on another app of the same test. Its catch-ups, recordings, traces and metrics count in this run, which waits until no app of the run records anything new.</summary>
    /// <example>
    /// <code>
    /// await carts.Given(On(orders, AddProduct(cartId, "socks"))).When(On(orders, CheckOut(cartId))).Then(ExpectResponse(Created));
    /// </code>
    /// </example>
    public static TestStep On(ApiSpecification app, TestStep step) => new OnStep(app, step);

    /// <summary>Any code, such as advancing a fake clock or triggering a job. It produces no response.</summary>
    /// <example>
    /// <code>
    /// Action(ctx =&gt; { clock.Advance(TimeSpan.FromDays(1)); return Task.CompletedTask; })
    /// </code>
    /// </example>
    public static TestStep Action(Func<StepContext, Task> run) => new ActionStep(run);

    /// <summary>
    /// Wraps the When request so that Ogooreck re-sends it, back to back, while any <c>ExpectResponse</c> or <c>ExpectError</c> expectation fails.
    /// Use it only for an app with no idle signal, such as a read model that lags behind; when the app has one, plug it in with <c>CatchUp(...)</c> instead.
    /// </summary>
    /// <remarks>
    /// Each attempt gets a fresh trace id. Spans and measurements of every attempt count for the test; messages count only from the final attempt.
    /// When the response expectations pass, catch-up runs and the other expectations run once. At the deadline the test fails with the last response.
    /// In When, it stops when all response expectations pass; in Given, it stops when the request succeeds (a status below 400).
    /// It takes only a <c>Request(...)</c> step.
    /// </remarks>
    /// <example>
    /// <code>
    /// await api.Given(AddProduct(orderId, "socks"), PlaceOrder(orderId))
    ///     .When(Eventually(GetOrder(orderId)))
    ///     .Then([ExpectResponse(OK, Body(new { status = "Placed" }))], ct);
    /// </code>
    /// </example>
    public static TestStep Eventually(TestStep request) =>
        request is RequestStep step
            ? new EventuallyStep(step)
            : throw new ArgumentException(
                "Eventually(...) takes a Request(...) step; Attempt, Action, Publish, AppendToStream and Eventually steps can't be re-sent.",
                nameof(request));

    /// <summary>Puts the messages on the app's bus through the function configured with <c>Publishing(...)</c>, as another module or system would.</summary>
    /// <example>
    /// <code>
    /// api.Given(Publish(new ShoppingCartCheckedOut(cartId))).When(GetOrder(cartId))
    /// </code>
    /// </example>
    public static TestStep Publish(params object[] messages) => new PublishStep(messages);

    /// <summary>Appends events to a stream through the function configured with <c>AppendingToStream(...)</c>. The Marten plugin configures it automatically.</summary>
    /// <example>
    /// <code>
    /// api.Given(AppendToStream(cartId, new ProductAdded(cartId, "socks"))).When(GetCart(cartId))
    /// </code>
    /// </example>
    public static TestStep AppendToStream(Guid streamId, params object[] events) => new AppendToStreamStep(streamId, events);

    /// <summary>Appends events to a string-identified stream through the function configured with <c>AppendingToStream(...)</c>.</summary>
    /// <example>
    /// <code>
    /// api.Given(AppendToStream("cart-123", new ProductAdded(cartId, "socks")))
    ///     .When(AppendToStream("cart-123", new ProductAdded(cartId, "shoes")))
    /// </code>
    /// </example>
    public static TestStep AppendToStream(string streamId, params object[] events) => new AppendToStreamStep(streamId, events);

    /// <summary>Checks the When step's status, showing the body on failure, then each response check.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(Created, Location($"/orders/{cartId}"), Body(new { status = "Placed" }))
    /// </code>
    /// </example>
    public static Expectation ExpectResponse(HttpStatusCode status, params ResponseExpectation[] expectations) =>
        ExpectResponse(status, _ => expectations);

    /// <summary>
    /// Checks the When step's status, showing the body on failure, then each response check that <paramref name="expectations"/> builds once the status matches.
    /// The function runs after the Given and When steps, so any check can use what they returned, such as a server-generated id or an earlier step's redirect.
    /// </summary>
    /// <example>
    /// <code>
    /// ExpectResponse(Found, ctx =&gt; [RedirectsTo($"/carts/{ctx.CreatedId()}")])
    /// </code>
    /// </example>
    public static Expectation ExpectResponse(HttpStatusCode status, Func<StepContext, ResponseExpectation[]> expectations) =>
        new(async outcome =>
        {
            var response = outcome.Response
                           ?? throw new AssertionException(
                               $"{outcome.When}: ExpectResponse({Describe(status)}) needs a response, but the When step is an {outcome.WhenKind}, which sends no request.");

            if (response.StatusCode != status)
                throw new AssertionException(
                    $"{outcome.When}: status: expected <{Describe(status)}>, but found <{Describe(response.StatusCode)}>. {await ProblemDetailsSupport.DescribeBody(response)}");

            foreach (var expectation in expectations(outcome.Context))
                await expectation.Verify(response, outcome);
        }, checksResponse: true);

    /// <summary>Checks the When step's error status.</summary>
    /// <example>
    /// <code>
    /// ExpectError(NotFound)
    /// </code>
    /// </example>
    public static Expectation ExpectError(HttpStatusCode status) => ExpectResponse(status);

    /// <summary>Checks the When step's error status and matches the problem details partially.</summary>
    /// <example>
    /// <code>
    /// ExpectError(Conflict, new { title = "Cart is closed" })
    /// </code>
    /// </example>
    [Obsolete("Pass a ProblemDetails (or ValidationProblemDetails) instance to ExpectError(HttpStatusCode, ProblemDetails), or use ExpectResponse(status, Body(...)) for non-ProblemDetails error bodies.")]
    public static Expectation ExpectError(HttpStatusCode status, object problemDetails) =>
        ExpectResponse(status, Body(problemDetails));

    /// <summary>
    /// Checks that the When step returned an RFC 9457 Problem Details response (<c>application/problem+json</c>) with <paramref name="status"/>,
    /// verifying every non-null field on <paramref name="problemDetails"/> (including <c>Errors</c> on <c>ValidationProblemDetails</c> / <c>HttpValidationProblemDetails</c> and <c>Extensions</c>).
    /// </summary>
    /// <example>
    /// <code>
    /// ExpectError(BadRequest, new HttpValidationProblemDetails(
    ///     new Dictionary&lt;string, string[]&gt; { ["product"] = ["Product is required"] }))
    /// </code>
    /// </example>
    public static Expectation ExpectError(HttpStatusCode status, Microsoft.AspNetCore.Mvc.ProblemDetails problemDetails) =>
        ExpectResponse(status, new ResponseExpectation((response, outcome) => ProblemDetailsSupport.Verify(response, outcome, problemDetails)));

    /// <summary>
    /// Matches the response JSON partially: every field of <paramref name="expected"/>, serialized with the specification's JSON options, must match.
    /// Field names follow the JSON options' <c>PropertyNameCaseInsensitive</c> setting.
    /// Extra response fields are allowed. Array order and length matter at every level.
    /// </summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, Body(new { cartId, products = new[] { "socks" } }))
    /// </code>
    /// </example>
    public static ResponseExpectation Body(object expected) =>
        new(async (response, outcome) =>
        {
            var expectedJson = JsonSerializer.Serialize(expected, expected.GetType(), outcome.Json);
            var actualJson = await response.Content.ReadAsStringAsync();
            if (string.IsNullOrWhiteSpace(actualJson))
                throw new AssertionException(
                    $"{outcome.When}: response body: expected {expectedJson}, but the response body is empty.");

            using var expectedDocument = JsonDocument.Parse(expectedJson);
            using var actualDocument = ParseResponse(actualJson, expectedJson, outcome);
            Expect.EquivalentWithEveryCollectionInOrder(
                ResponseJson.FieldsOf(actualDocument.RootElement, expectedDocument.RootElement, outcome.Json.PropertyNameCaseInsensitive),
                ResponseJson.Value(expectedDocument.RootElement),
                $"{outcome.When}: response body {actualJson} differs from the expected {expectedJson} at");
        });

    /// <summary>
    /// Matches the response JSON partially, like <see cref="Body(object)"/>, against the object that <paramref name="expected"/> builds when Then checks the response.
    /// The function runs after the Given and When steps, so it sees the ids the server generated, through <see cref="StepContext.CreatedId{T}"/>,
    /// and the values the test captured while those steps ran. <c>Body(new { ... })</c> builds its object when the test defines Then, before any step runs.
    /// A typed record states every field, so its null fields must be null in the response too.
    /// </summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, Body(ctx =&gt; new Cart(ctx.CreatedId(), [], CartStatus.Open, 0)))
    /// </code>
    /// </example>
    public static ResponseExpectation Body(Func<StepContext, object> expected) =>
        new((response, outcome) => Body(expected(outcome.Context)).Verify(response, outcome));

    /// <summary>
    /// Deserializes the response with the specification's JSON options and runs your assertions.
    /// Use this when comparing known fields with <see cref="Body(object)"/> cannot express the check.
    /// </summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, Body&lt;Order&gt;(order =&gt; Assert.Equal(OrderStatus.Placed, order.Status)))
    /// </code>
    /// </example>
    public static ResponseExpectation Body<T>(Action<T> check) =>
        new(async (response, outcome) => check(await response.GetResultFromJson<T>(outcome.Json)));

    /// <summary>Requires exact values of the given response headers.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, Headers(("X-Version", "4")))
    /// </code>
    /// </example>
    public static ResponseExpectation Headers(params (string Name, string Value)[] expected) =>
        Check((response, outcome) =>
        {
            foreach (var (name, value) in expected)
                Expect.Equal(HeaderValue(response, name) ?? "no such header", value, $"{outcome.When}: header {name}");
        });

    /// <summary>Requires the <c>ETag</c> header, for example <c>ETag(WeakETag(2))</c>.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, ETag(WeakETag(2)))
    /// </code>
    /// </example>
    public static ResponseExpectation ETag(string expected) =>
        Check((response, outcome) =>
            Expect.Equal(response.Headers.ETag?.ToString() ?? "no ETag header", expected, $"{outcome.When}: ETag"));

    /// <summary>Formats a weak entity tag, <c>W/"n"</c>.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, ETag(WeakETag(2)))
    /// </code>
    /// </example>
    public static string WeakETag(long version) => new EntityTagHeaderValue($"\"{version}\"", true).ToString();

    /// <summary>Requires the <c>Location</c> header.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(Created, Location($"/orders/{cartId}"))
    /// </code>
    /// </example>
    public static ResponseExpectation Location(string expected) =>
        Check((response, outcome) =>
            Expect.Equal(response.Headers.Location?.OriginalString ?? "no Location header", expected,
                $"{outcome.When}: Location"));

    /// <summary>Requires a <c>Location</c> header that matches <paramref name="matches"/>, for example a server-generated one.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(Created, Location(l =&gt; l.StartsWith("/api/products/")))
    /// </code>
    /// </example>
    public static ResponseExpectation Location(Func<string, bool> matches) =>
        Check((response, outcome) =>
        {
            var location = response.Headers.Location?.OriginalString;
            Expect.That(location is not null,
                $"{outcome.When}: expected a Location that matches the condition, but the response has no Location header.");
            Expect.That(matches(location), $"{outcome.When}: Location <{location}> does not match the expected condition.");
        });

    /// <summary>Runs a custom check of the response.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, Satisfying(response =&gt; Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType)))
    /// </code>
    /// </example>
    public static ResponseExpectation Satisfying(Action<HttpResponseMessage> check) =>
        Check((response, _) => check(response));

    /// <summary>Runs a custom asynchronous check of the response.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, Satisfying(async response =&gt; ids.Add(await response.Content.ReadAsStringAsync(ct))))
    /// </code>
    /// </example>
    public static ResponseExpectation Satisfying(Func<HttpResponseMessage, Task> check) =>
        new((response, _) => check(response));

    /// <summary>Requires an HTML response that contains every fragment.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, HtmlContaining("Order placed", orderId.ToString()))
    /// </code>
    /// </example>
    public static ResponseExpectation HtmlContaining(params string[] fragments) =>
        new(async (response, outcome) =>
        {
            var html = await HtmlOf(response, outcome);
            var missing = fragments.Where(fragment => !html.Contains(fragment, StringComparison.Ordinal)).ToArray();
            Expect.That(missing.Length == 0,
                $"{outcome.When}: expected the HTML to contain <{string.Join(">, <", missing)}>, but it does not. HTML: {html}");
        });

    /// <summary>
    /// Requires an HTML response that contains every fragment that <paramref name="fragments"/> builds when Then checks the response.
    /// The function runs after the Given and When steps, so it sees the ids the server generated, through <see cref="StepContext.CreatedId{T}"/>,
    /// and the values the test captured while those steps ran. <c>HtmlContaining("...")</c> takes its fragments when the test defines Then, before any step runs.
    /// </summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, HtmlContaining(ctx =&gt; [$"Cart {ctx.CreatedId()}"]))
    /// </code>
    /// </example>
    public static ResponseExpectation HtmlContaining(Func<StepContext, string[]> fragments) =>
        new((response, outcome) => HtmlContaining(fragments(outcome.Context)).Verify(response, outcome));

    /// <summary>Requires an HTML response that contains none of the fragments.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(OK, HtmlNotContaining("Payment failed"))
    /// </code>
    /// </example>
    public static ResponseExpectation HtmlNotContaining(params string[] fragments) =>
        new(async (response, outcome) =>
        {
            var html = await HtmlOf(response, outcome);
            var found = fragments.Where(fragment => html.Contains(fragment, StringComparison.Ordinal)).ToArray();
            Expect.That(found.Length == 0,
                $"{outcome.When}: expected the HTML not to contain <{string.Join(">, <", found)}>, but it does. HTML: {html}");
        });

    /// <summary>
    /// Requires a <c>Set-Cookie</c> header for the cookie <paramref name="name"/> that contains every part, such as its value or an attribute.
    /// The parts are compared ignoring case, because servers write attribute names differently: ASP.NET Core writes <c>max-age</c> where others write <c>Max-Age</c>.
    /// When the response sets the cookie more than once, the last one counts, as in a browser.
    /// </summary>
    /// <example>
    /// <code>
    /// ExpectResponse(NoContent, SetsCookie("cart", $"cart={cartId}", "Max-Age=2592000", "HttpOnly"))
    /// </code>
    /// </example>
    public static ResponseExpectation SetsCookie(string name, params string[] parts) =>
        Check((response, outcome) =>
        {
            var cookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToArray() : [];
            Expect.That(cookies.Length > 0,
                $"{outcome.When}: expected a Set-Cookie for <{name}>, but the response sets no cookies.");
            var cookie = cookies.LastOrDefault(cookie => cookie.StartsWith($"{name}=", StringComparison.Ordinal));
            Expect.That(cookie is not null,
                $"{outcome.When}: expected a Set-Cookie for <{name}>, but the response sets <{string.Join(">, <", cookies)}>.");
            var missing = parts.Where(part => !cookie.Contains(part, StringComparison.OrdinalIgnoreCase)).ToArray();
            Expect.That(missing.Length == 0,
                $"{outcome.When}: expected the Set-Cookie of <{name}> to contain <{string.Join(">, <", missing)}>, but it does not. Set-Cookie: {cookie}");
        });

    /// <summary>Requires a <c>Location</c> whose path, without <c>;</c> parameters and query, is <paramref name="path"/>.</summary>
    /// <example>
    /// <code>
    /// ExpectResponse(Redirect, RedirectsTo($"/orders/{orderId}"))
    /// </code>
    /// </example>
    public static ResponseExpectation RedirectsTo(string path) =>
        Check((response, outcome) =>
        {
            var location = response.Headers.Location;
            Expect.That(location is not null,
                $"{outcome.When}: expected a redirect to <{path}>, but the response has no Location header.");
            var locationPath = new Uri(AnyBase, location).AbsolutePath.Split(';')[0];
            Expect.Equal(locationPath, path, $"{outcome.When}: path of Location {location.OriginalString}");
        });

    internal static string Describe(HttpStatusCode status) => $"{(int)status} {status}";

    internal static string Describe(HttpRequestMessage? request) =>
        $"{request?.Method} {request?.RequestUri?.PathAndQuery}";

    private static ResponseExpectation Check(Action<HttpResponseMessage, Outcome> check) =>
        new((response, outcome) =>
        {
            check(response, outcome);
            return Task.CompletedTask;
        });

    private static JsonDocument ParseResponse(string actualJson, string expectedJson, Outcome outcome)
    {
        try
        {
            return JsonDocument.Parse(actualJson);
        }
        catch (JsonException exception)
        {
            throw new AssertionException(
                $"{outcome.When}: response body: expected {expectedJson}, but the response body is not JSON: {actualJson}. The JSON parser reported: {exception.Message}",
                exception);
        }
    }

    private static readonly Uri AnyBase = new("http://localhost");

    private static string? HeaderValue(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values)
            ? string.Join(", ", values)
            : null;

    private static async Task<string> HtmlOf(HttpResponseMessage response, Outcome outcome)
    {
        var contentType = response.Content.Headers.ContentType?.ToString();
        Expect.That(string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase),
            $"{outcome.When}: expected an HTML response, but the content type is {contentType ?? "missing"}.");
        return await response.Content.ReadAsStringAsync();
    }
}
