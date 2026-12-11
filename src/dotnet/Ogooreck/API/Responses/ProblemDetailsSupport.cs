using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Ogooreck.Assertions;

namespace Ogooreck.API;

internal static class ProblemDetailsSupport
{
    public const string MediaType = "application/problem+json";

    public static async Task<string> DescribeBody(HttpResponseMessage response, CancellationToken ct = default)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        return TrySummarize(response, body) is { } summary
            ? $"Problem: {summary}. Body: {body}"
            : $"Body: {body}";
    }

    public static async Task Verify(HttpResponseMessage response, Outcome outcome, ProblemDetails expected)
    {
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.Equals(mediaType, MediaType, StringComparison.OrdinalIgnoreCase))
            throw new AssertionException(
                $"{outcome.When}: problem details: expected Content-Type <{MediaType}>, but found <{mediaType ?? "(none)"}>.");

        var body = await response.Content.ReadAsStringAsync(outcome.CancellationToken);
        using var document = ParseObject(body, outcome);
        var root = document.RootElement;

        var expectedStatus = expected.Status ?? (int)response.StatusCode;
        if (TryGetProperty(root, "status", out var statusElement)
            && statusElement.ValueKind == JsonValueKind.Number
            && statusElement.TryGetInt32(out var actualStatus)
            && actualStatus != expectedStatus)
            throw new AssertionException(
                $"{outcome.When}: problem details: status field <{actualStatus}> does not match expected <{expectedStatus}>.");

        VerifyField(root, outcome, "title", expected.Title);
        VerifyField(root, outcome, "detail", expected.Detail);
        VerifyField(root, outcome, "type", expected.Type);
        VerifyField(root, outcome, "instance", expected.Instance);

        if (expected is HttpValidationProblemDetails { Errors.Count: > 0 } validation)
            VerifyErrors(root, outcome, validation.Errors);

        if (expected.Extensions.Count > 0)
            VerifyExtensions(root, outcome, expected.Extensions);
    }

    private static JsonDocument ParseObject(string body, Outcome outcome)
    {
        try
        {
            var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                return document;
            document.Dispose();
        }
        catch (JsonException)
        {
        }

        throw new AssertionException($"{outcome.When}: problem details: expected a JSON object, but found: {body}");
    }

    private static void VerifyField(JsonElement root, Outcome outcome, string name, string? expected)
    {
        if (expected is null)
            return;
        var actual = TryGetString(root, name);
        if (actual != expected)
            throw new AssertionException(
                $"{outcome.When}: problem details: {name}: expected <{expected}>, but found <{actual ?? "(missing)"}>.");
    }

    private static void VerifyErrors(JsonElement root, Outcome outcome, IDictionary<string, string[]> expected)
    {
        if (!TryGetProperty(root, "errors", out var errorsElement) || errorsElement.ValueKind != JsonValueKind.Object)
            throw new AssertionException($"{outcome.When}: problem details: expected an errors object, but found none.");

        foreach (var (field, expectedMessages) in expected)
        {
            if (!TryGetProperty(errorsElement, field, out var fieldElement) || fieldElement.ValueKind != JsonValueKind.Array)
                throw new AssertionException(
                    $"{outcome.When}: problem details: errors[{field}]: expected [{string.Join(", ", expectedMessages)}], but the field was missing.");

            var actualMessages = fieldElement.EnumerateArray().Select(item => item.GetString()).ToArray();
            if (!actualMessages.SequenceEqual(expectedMessages))
                throw new AssertionException(
                    $"{outcome.When}: problem details: errors[{field}]: expected [{string.Join(", ", expectedMessages)}], but found [{string.Join(", ", actualMessages)}].");
        }
    }

    private static void VerifyExtensions(JsonElement root, Outcome outcome, IDictionary<string, object?> extensions)
    {
        using var expected = JsonDocument.Parse(JsonSerializer.Serialize(extensions, outcome.Json));
        Expect.EquivalentWithEveryCollectionInOrder(
            ResponseJson.FieldsOf(root, expected.RootElement, outcome.Json.PropertyNameCaseInsensitive),
            ResponseJson.Value(expected.RootElement),
            $"{outcome.When}: problem details");
    }

    private static string? TrySummarize(HttpResponseMessage response, string body)
    {
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, MediaType, StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            var root = document.RootElement;
            var parts = new List<string>();
            if (TryGetString(root, "title") is { Length: > 0 } title)
                parts.Add(title);
            if (TryGetString(root, "detail") is { Length: > 0 } detail)
                parts.Add(detail);
            if (TryGetProperty(root, "errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
            {
                var formatted = errors.EnumerateObject()
                    .Select(property =>
                        $"{property.Name}: {(property.Value.ValueKind == JsonValueKind.Array ? string.Join(", ", property.Value.EnumerateArray().Select(item => item.GetString())) : property.Value.ToString())}")
                    .ToArray();
                if (formatted.Length > 0)
                    parts.Add($"errors: {string.Join("; ", formatted)}");
            }

            return parts.Count > 0 ? string.Join(" — ", parts) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }

        value = default;
        return false;
    }

    private static string? TryGetString(JsonElement element, string name) =>
        TryGetProperty(element, name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
