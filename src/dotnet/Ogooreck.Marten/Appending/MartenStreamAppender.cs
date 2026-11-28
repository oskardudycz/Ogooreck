using Marten;
using Ogooreck.API;

namespace Ogooreck.Marten;

internal sealed class MartenStreamAppender(IDocumentStore store): IStreamAppender
{
    public async Task AppendToStream(AppendToStreamRequest request, CancellationToken ct)
    {
        await using var session = store.LightweightSession();
        session.SetHeader("traceparent", request.Traceparent);
        if (request.StreamId is Guid id)
            session.Events.Append(id, request.Events);
        else
            session.Events.Append((string)request.StreamId, request.Events);
        await session.SaveChangesAsync(ct);
    }
}
