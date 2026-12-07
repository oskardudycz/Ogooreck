using System.Collections.ObjectModel;
using Ogooreck.Assertions;

namespace Ogooreck.API;

/// <summary>
/// The responses to one request, by method and path, that the earlier steps received, in the order they arrived, as <see cref="StepContext.ResponsesOf"/> returns them.
/// Reach for it to read the response to a request a scenario sent more than once, such as the first and the second checkout of a cart, without counting steps.
/// Its indexer, <see cref="First"/>, <see cref="Last"/> and <see cref="Single"/> fail with a message that lists the requests the steps sent.
/// They are its own methods, so they apply when called on it directly; after another LINQ call, such as <c>Where</c>, LINQ's own methods and messages apply.
/// </summary>
/// <example>
/// <code>
/// Get(ctx =&gt; ctx.ResponsesOf(HttpMethod.Post, $"/carts/{cartId}/checkout").Single().Headers.Location!.OriginalString)
/// </code>
/// </example>
public sealed class RecordedResponses: ReadOnlyCollection<HttpResponseMessage>
{
    private readonly string step;
    private readonly string request;
    private readonly string[] matching;
    private readonly string[] sent;

    internal RecordedResponses(string step, string request, IReadOnlyList<(HttpResponseMessage Response, string Description)> matching, string[] sent)
        : base([.. matching.Select(one => one.Response)])
    {
        this.step = step;
        this.request = request;
        this.matching = [.. matching.Select((one, index) => $"[{index}] {one.Description}")];
        this.sent = sent;
    }

    /// <summary>The response at <paramref name="index"/>, counted from 0 in the order the responses arrived; fails listing the responses when there is none at that index, and the requests the steps sent when none matched.</summary>
    /// <example>
    /// <code>
    /// ctx.ResponsesOf(HttpMethod.Post, $"/carts/{cartId}/products")[1]
    /// </code>
    /// </example>
    public new HttpResponseMessage this[int index]
    {
        get
        {
            ThrowIfNone();
            return Items.ElementAtOrDefault(index)
                   ?? throw new AssertionException($"{step}: asked for {request} [{index}], but there were {Count}{Listed()}.");
        }
    }

    /// <summary>The response that arrived first; fails listing the requests the steps sent when none matched.</summary>
    /// <example>
    /// <code>
    /// ctx.ResponsesOf(HttpMethod.Post, $"/carts/{cartId}/checkout").First()
    /// </code>
    /// </example>
    public HttpResponseMessage First()
    {
        ThrowIfNone();
        return Items[0];
    }

    /// <summary>The response that arrived last; fails listing the requests the steps sent when none matched.</summary>
    /// <example>
    /// <code>
    /// ctx.ResponsesOf(HttpMethod.Post, $"/carts/{cartId}/checkout").Last()
    /// </code>
    /// </example>
    public HttpResponseMessage Last()
    {
        ThrowIfNone();
        return Items[^1];
    }

    /// <summary>The response to the only one of the requests; fails listing the requests when none or several matched.</summary>
    /// <example>
    /// <code>
    /// ctx.ResponsesOf(HttpMethod.Post, $"/carts/{cartId}/checkout").Single()
    /// </code>
    /// </example>
    public HttpResponseMessage Single()
    {
        ThrowIfNone();
        return Count == 1
            ? Items[0]
            : throw new AssertionException(
                $"{step}: {Count} earlier requests were {request}, so there is no single one{Listed()}. Pick one with First(), Last() or an index.");
    }

    private void ThrowIfNone()
    {
        if (Count == 0)
            throw new AssertionException(
                $"{step}: no earlier request was {request}. Earlier requests: {(sent.Length > 0 ? string.Join("; ", sent) : "none")}.");
    }

    private string Listed() => $": {string.Join("; ", matching)}";
}
