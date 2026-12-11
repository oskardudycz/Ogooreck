using System.Text.Json;
using Xunit;

namespace Ogooreck.Mcp.Tests.Fixtures;

internal static class OutputSchema
{
    public static void AssertHasEveryRequiredProperty(JsonElement schema, JsonElement value, string path)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required))
                foreach (var name in required.EnumerateArray().Select(name => name.GetString()!))
                    Assert.True(value.TryGetProperty(name, out _), $"{path} has no {name}, which its output schema requires.");
            if (schema.TryGetProperty("properties", out var properties))
                foreach (var property in properties.EnumerateObject())
                    if (value.TryGetProperty(property.Name, out var child))
                        AssertHasEveryRequiredProperty(property.Value, child, $"{path}.{property.Name}");
        }

        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var items))
            foreach (var item in value.EnumerateArray())
                AssertHasEveryRequiredProperty(items, item, $"{path}[]");
    }
}
