using System.Text.Json;

namespace Ogooreck.API;

internal sealed record ConsumerReport(string Consumer, Observed Message, Exception? Error)
{
    public string Describe(string happened, JsonSerializerOptions? json)
    {
        var message = Message.Message;
        var described = $"{Consumer} {happened} {message.GetType().Name} {JsonSerializer.Serialize(message, message.GetType(), json)}";
        return Error is null ? described : $"{described}: {Error.Message}";
    }
}
