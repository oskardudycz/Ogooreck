using System.Text.Json;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Ogooreck.Mcp.Tests.Fixtures;

internal static class ToolResults
{
    public static T Structured<T>(CallToolResult result)
    {
        Assert.True(result.StructuredContent is not null, $"The tool returned no structured content: {Text(result)}");
        return JsonSerializer.Deserialize<T>(result.StructuredContent!.Value, JsonSerializerOptions.Web)!;
    }

    public static string Text(CallToolResult result) =>
        string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
}
