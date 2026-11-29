using System.Text.Json;
using Ogooreck.API;

namespace Ogooreck.RabbitMQ;

internal sealed record PluginSettings
{
    public MessageReader Reader { get; init; } = new();

    public MessageHeaders Headers { get; init; } = new();

    public JsonSerializerOptions Json { get; init; } = JsonSerializerOptions.Web;

    public Func<RabbitMQMessage, Observed>? Read { get; init; }

    public ICatchUp? CatchUp { get; init; }

    public int Attempts { get; init; } = 3;

    public string[] WaitingOnlyFor { get; init; } = [];

    public RabbitMQPublishing? Publishing { get; init; }
}
