using System.Text.Json;
using Ogooreck.API;
using RabbitMQ.Client;

namespace Ogooreck.RabbitMQ;

internal sealed record PluginSettings
{
    public MessageReader Reader { get; init; } = new();

    public Func<RabbitMQMessage, Observed>? Read { get; init; }

    public Func<CancellationToken, Task>? CatchUp { get; init; }

    public Func<IConnection, PublishRequest, JsonSerializerOptions, CancellationToken, Task>? Publishing { get; init; }
}
