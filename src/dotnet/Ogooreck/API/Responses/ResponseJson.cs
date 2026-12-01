using System.Text.Json;

namespace Ogooreck.API;

internal static class ResponseJson
{
    public static object? Value(JsonElement json) =>
        json.ValueKind switch
        {
            JsonValueKind.Object => json.EnumerateObject().ToDictionary(field => field.Name, field => Value(field.Value)),
            JsonValueKind.Array => json.EnumerateArray().Select(Value).ToList(),
            JsonValueKind.String => json.GetString(),
            JsonValueKind.Number => json.TryGetDecimal(out var number) ? number : json.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };

    public static object? FieldsOf(JsonElement actual, JsonElement expected, bool ignoreCase) =>
        (actual.ValueKind, expected.ValueKind) switch
        {
            (JsonValueKind.Object, JsonValueKind.Object) => expected.EnumerateObject().ToDictionary(
                field => field.Name,
                field => FieldOf(actual, field, ignoreCase)),
            (JsonValueKind.Array, JsonValueKind.Array) => actual.EnumerateArray().Select((item, index) =>
                index < expected.GetArrayLength() ? FieldsOf(item, expected[index], ignoreCase) : Value(item)).ToList(),
            _ => Value(actual)
        };

    private static object? FieldOf(JsonElement actual, JsonProperty expected, bool ignoreCase)
    {
        var value = ignoreCase
            ? actual.EnumerateObject().LastOrDefault(field =>
                string.Equals(field.Name, expected.Name, StringComparison.OrdinalIgnoreCase)).Value
            : actual.TryGetProperty(expected.Name, out var exact) ? exact : default;

        return value.ValueKind == JsonValueKind.Undefined ? Missing : FieldsOf(value, expected.Value, ignoreCase);
    }

    private static readonly MissingField Missing = new();

    private sealed class MissingField
    {
        public override string ToString() => "no such field";
    }
}
