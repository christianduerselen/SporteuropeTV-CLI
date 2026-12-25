using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SporteuropeTV.Cli.Api;

/// <summary>Keeps stream keys and similar values out of the tool's output.</summary>
internal static partial class Secrets
{
    public const string Placeholder = "<hidden>";

    [GeneratedRegex("stream_key|passphrase|^pin$|token|secret|password|^delete_url$|^clear_all_devices_url$", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    /// <summary>A copy of <paramref name="node"/> in which every text value with a secret-looking name is replaced.</summary>
    public static JsonNode? Scrub(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject source:
                var result = new JsonObject();
                foreach (var (name, value) in source)
                {
                    var isSecretText = value is JsonValue v && v.GetValueKind() == JsonValueKind.String && SecretName().IsMatch(name);
                    result[name] = isSecretText ? Placeholder : Scrub(value);
                }
                return result;
            case JsonArray source:
                return new JsonArray(source.Select(Scrub).ToArray());
            default:
                return node?.DeepClone();
        }
    }
}
