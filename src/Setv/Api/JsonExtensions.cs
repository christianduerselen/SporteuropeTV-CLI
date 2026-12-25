using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SporteuropeTV.Cli.Api;

/// <summary>
/// Null-tolerant access to API answers. The web API is undocumented, so answers are read as loose JSON
/// instead of fixed types: a missing or renamed field then shows up as an empty value, not as a crash.
/// </summary>
internal static class JsonExtensions
{
    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The member <paramref name="key"/>, or null when the node is no object or has no such member.</summary>
    public static JsonNode? At(this JsonNode? node, string key) =>
        node is JsonObject o && o.TryGetPropertyValue(key, out var value) ? value : null;

    /// <summary>The member as text: strings as they are, other values in their JSON form.</summary>
    public static string? Str(this JsonNode? node, string key)
    {
        var value = node.At(key);
        return value switch
        {
            null => null,
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
            _ => value.ToJsonString(),
        };
    }

    public static int? Int(this JsonNode? node, string key) =>
        node.At(key) is JsonValue v && v.TryGetValue<int>(out var number) ? number : null;

    public static long? Long(this JsonNode? node, string key) =>
        node.At(key) is JsonValue v && v.TryGetValue<long>(out var number) ? number : null;

    public static bool Flag(this JsonNode? node, string key) =>
        node.At(key) is JsonValue v && v.GetValueKind() == JsonValueKind.True;

    /// <summary>The elements of an array, or nothing when the node is no array.</summary>
    public static IEnumerable<JsonNode?> Items(this JsonNode? node) => node as JsonArray ?? [];

    /// <summary>Answers come either bare or wrapped as { "<paramref name="key"/>": ... }.</summary>
    public static JsonNode? Unwrap(this JsonNode? node, string key) => node.At(key) ?? node;

    /// <summary>Indented JSON with umlauts and other non-ASCII characters left readable.</summary>
    public static string ToPrettyJson(this JsonNode? node) => node is null ? "null" : node.ToJsonString(Pretty);
}
