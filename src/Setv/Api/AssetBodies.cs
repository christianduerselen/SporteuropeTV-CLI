using System.Text.Json.Nodes;

namespace SporteuropeTV.Cli.Api;

/// <summary>Builds the request bodies the web form of sporteurope.tv sends when a post is saved.</summary>
internal static class AssetBodies
{
    /// <summary>Content languages of the platform. Every translated field carries all of them.</summary>
    public static readonly string[] Languages = ["de", "en", "it", "fr"];

    public const int TitleMin = 10, TitleMax = 250, DescriptionMin = 10, DescriptionMax = 1200;

    /// <summary>A translated field with <paramref name="value"/> in one language and <paramref name="empty"/> in the others.</summary>
    public static JsonObject I18n(string language, string? value, string? empty)
    {
        var field = new JsonObject();
        foreach (var l in Languages) field[l] = l == language ? value : empty;
        return field;
    }

    /// <summary>Body for a new livestream post. Always a draft: publishing is a separate, deliberate step.</summary>
    public static JsonObject NewLivestreamDraft(string language, string title, string description, string livestreamId, string startUtc, string? imageId) =>
        new()
        {
            ["status"] = "DRAFT",
            ["primary_language"] = language,
            ["name_i18n"] = I18n(language, title, ""),
            ["description_i18n"] = I18n(language, description, ""),
            ["type"] = "LIVESTREAM",
            ["image_id_i18n"] = I18n(language, imageId, null),
            ["test_asset"] = false,
            ["monetizations"] = new JsonArray(),
            ["asset_live_streams"] = new JsonArray(new JsonObject
            {
                ["live_stream_id"] = livestreamId,
                ["audio_languages"] = new JsonArray(language),
                ["label_i18n"] = null,
            }),
            ["content_start_date"] = startUtc,
            ["product_ids"] = null,
            ["price_in_cents"] = null,
            ["video_ids"] = null,
        };

    /// <summary>
    /// Turns a post as the API returns it into the body the web form sends on save. The API has no partial
    /// update, so every change (text, image, status) sends the complete post back.
    /// </summary>
    public static JsonObject FromAsset(JsonNode? asset, string fallbackLanguage)
    {
        var status = asset.Str("status");
        var type = asset.Str("type");
        var language = PrimaryLanguage(asset, fallbackLanguage);

        JsonArray? liveStreams = null;
        if (type == "LIVESTREAM")
        {
            liveStreams = new JsonArray();
            foreach (var ls in asset.At("live_streams").Items())
            {
                var audio = ls.At("audio_languages") as JsonArray;
                liveStreams.Add(new JsonObject
                {
                    ["live_stream_id"] = ls.At("live_stream_id")?.DeepClone(),
                    ["audio_languages"] = audio is { Count: > 0 } ? audio.DeepClone() : new JsonArray(language),
                    ["label_i18n"] = ls.At("label_i18n")?.DeepClone(),
                });
            }
        }

        var videoIds = new JsonArray(asset.At("videos").Items().Select(v => v.At("id")?.DeepClone()).ToArray());

        return new JsonObject
        {
            ["status"] = status,
            ["publish_at"] = status == "SCHEDULED" ? asset.At("publish_at")?.DeepClone() : null,
            ["primary_language"] = language,
            ["name_i18n"] = AllLanguages(asset.At("name_i18n"), ""),
            ["description_i18n"] = AllLanguages(asset.At("description_i18n"), ""),
            ["type"] = type,
            ["image_id_i18n"] = AllLanguages(asset.At("image_id_i18n"), null),
            ["test_asset"] = asset.Flag("test_asset"),
            ["monetizations"] = asset.At("monetizations") is JsonArray { Count: > 0 } m ? m.DeepClone() : new JsonArray(),
            ["asset_live_streams"] = liveStreams,
            ["content_start_date"] = asset.At("content_start_date")?.DeepClone(),
            ["product_ids"] = asset.At("product_ids") is JsonArray { Count: > 0 } p ? p.DeepClone() : null,
            ["price_in_cents"] = asset.At("price_in_cents")?.DeepClone(),
            ["video_ids"] = videoIds.Count > 0 ? videoIds : null,
        };
    }

    public static string PrimaryLanguage(JsonNode? asset, string fallbackLanguage) =>
        asset.Str("primary_language") is { Length: > 0 } language ? language : fallbackLanguage;

    /// <summary>Reports a title or description the platform would reject. Null values are not checked.</summary>
    public static void CheckLengths(string? title, string? description)
    {
        Check("Title", title, TitleMin, TitleMax);
        Check("Description", description, DescriptionMin, DescriptionMax);

        static void Check(string what, string? text, int min, int max)
        {
            if (text is null) return;
            var length = text.EnumerateRunes().Count();
            if (length < min || length > max)
                throw new SetvException($"{what} must have {min} to {max} characters (has {length}).");
        }
    }

    private static JsonObject AllLanguages(JsonNode? field, string? empty)
    {
        var result = new JsonObject();
        foreach (var l in Languages) result[l] = field.At(l)?.DeepClone() ?? (JsonNode?)empty;
        return result;
    }
}
