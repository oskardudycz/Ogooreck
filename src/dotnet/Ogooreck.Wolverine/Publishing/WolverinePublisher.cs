using Ogooreck.API;
using Wolverine;

namespace Ogooreck.Wolverine;

internal sealed class WolverinePublisher(IMessageBus bus): IMessagePublisher
{
    public async Task Publish(PublishRequest request, CancellationToken ct)
    {
        foreach (var message in request.Messages)
            await bus.PublishAsync(message);
    }
}
