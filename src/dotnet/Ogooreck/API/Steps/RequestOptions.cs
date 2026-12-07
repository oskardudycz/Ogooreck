namespace Ogooreck.API;

/// <summary>What <see cref="ApiSpecification.Get(string, RequestOptions?)"/>, <c>Post</c> and the other HTTP method steps send besides the path and the body.</summary>
/// <example>
/// <code>
/// Put($"/carts/{cartId}", cart, new() { Headers = [("If-Match", etag)] })
/// </code>
/// </example>
public sealed class RequestOptions
{
    /// <summary>
    /// Query parameters added to the path, escaped: the properties of an object, such as <c>new { filter = "socks", page = 2 }</c>, or the entries of a dictionary.
    /// A list repeats its parameter, and a null value is left out.
    /// </summary>
    /// <example>
    /// <code>
    /// Get("/products", new() { Query = new { filter = "socks", page = 2 } })
    /// </code>
    /// </example>
    public object? Query { get; init; }

    /// <summary>Request headers. A body header, such as <c>Content-Type</c>, replaces the one of the JSON body.</summary>
    /// <example>
    /// <code>
    /// Put($"/carts/{cartId}", cart, new() { Headers = [("If-Match", etag)] })
    /// </code>
    /// </example>
    public (string Name, string Value)[]? Headers { get; init; }

    /// <summary>Changes the request before it is sent, for anything the other options don't set, such as a header built from the earlier steps.</summary>
    /// <example>
    /// <code>
    /// Get("/carts", new() { Configure = (request, ctx) =&gt; request.Headers.Add("X-Cart", ctx.CreatedId()) })
    /// </code>
    /// </example>
    public Action<HttpRequestMessage, StepContext>? Configure { get; init; }

    /// <summary>
    /// Sends the cookies that the earlier responses set, <see cref="StepContext.Cookies"/>, whose domain and path match the request's URL, in the <c>Cookie</c> header, as a browser does.
    /// Each step turns it on for itself, so the steps of one scenario can act as two browsers: a step without it sends no cookies.
    /// </summary>
    /// <example>
    /// <code>
    /// Get("/carts/remembered", new() { SendCookies = true })
    /// </code>
    /// </example>
    public bool SendCookies { get; init; }
}
