using System.Text.Json;

namespace Ogooreck.API;

internal sealed record ConsumerReport(string Consumer, Observed? Message, Exception? Error)
{
    public string DescribeFailure(JsonSerializerOptions? json) =>
        Described(Message is null ? $"{Consumer} failed" : $"{Consumer} failed on {Describe(Message, json)}");

    public string DescribeSkip(JsonSerializerOptions? json) => Described($"{Consumer} skipped {Describe(Message!, json)}");

    private string Described(string happened) => Error is null ? happened : $"{happened}: {Error.Message}";

    private static string Describe(Observed observed, JsonSerializerOptions? json)
    {
        var message = observed.Message;
        return $"{message.GetType().Name} {JsonSerializer.Serialize(message, message.GetType(), json)}";
    }
}
