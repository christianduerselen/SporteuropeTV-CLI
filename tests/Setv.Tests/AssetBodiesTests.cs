using System.Text.Json.Nodes;
using SporteuropeTV.Cli;
using SporteuropeTV.Cli.Api;

namespace Setv.Tests;

public class AssetBodiesTests
{
    [Fact]
    public void New_post_is_a_draft_in_the_chosen_language()
    {
        var body = AssetBodies.NewLivestreamDraft("en", "League: Home vs. Away", "A description.", "input-1", "2026-11-29T14:45:00.000Z", "image-1");

        Assert.Equal("DRAFT", body.Str("status"));
        Assert.Equal("LIVESTREAM", body.Str("type"));
        Assert.Equal("en", body.Str("primary_language"));
        Assert.Equal("""{"de":"","en":"League: Home vs. Away","it":"","fr":""}""", body["name_i18n"]!.ToJsonString());
        Assert.Equal("""{"de":null,"en":"image-1","it":null,"fr":null}""", body["image_id_i18n"]!.ToJsonString());
        Assert.Equal("""[{"live_stream_id":"input-1","audio_languages":["en"],"label_i18n":null}]""", body["asset_live_streams"]!.ToJsonString());
        Assert.Equal("2026-11-29T14:45:00.000Z", body.Str("content_start_date"));
    }

    [Fact]
    public void Saving_an_existing_post_sends_it_back_complete()
    {
        var asset = JsonNode.Parse("""
            {
              "id": "a1", "status": "PUBLISHED", "type": "LIVESTREAM", "primary_language": "de",
              "publish_at": "2026-01-01T00:00:00Z",
              "name_i18n": { "de": "Titel", "en": null },
              "description_i18n": { "de": "Text" },
              "image_id_i18n": { "de": "img" },
              "test_asset": false, "monetizations": [],
              "live_streams": [ { "live_stream_id": "input-1", "audio_languages": ["de"], "label_i18n": null, "livestream": { "stream_key": "x" } } ],
              "content_start_date": "2026-11-29T14:45:00.000000Z",
              "product_ids": [], "price_in_cents": null, "videos": []
            }
            """);

        var body = AssetBodies.FromAsset(asset, "en");

        Assert.Equal("PUBLISHED", body.Str("status"));
        Assert.Null(body["publish_at"]); // only kept for scheduled posts
        Assert.Equal("""{"de":"Titel","en":"","it":"","fr":""}""", body["name_i18n"]!.ToJsonString());
        Assert.Equal("""{"de":"img","en":null,"it":null,"fr":null}""", body["image_id_i18n"]!.ToJsonString());
        Assert.Equal("""[{"live_stream_id":"input-1","audio_languages":["de"],"label_i18n":null}]""", body["asset_live_streams"]!.ToJsonString());
        Assert.Equal("[]", body["monetizations"]!.ToJsonString());
        Assert.Null(body["product_ids"]);
        Assert.Null(body["video_ids"]);
        Assert.False(body.ContainsKey("id"));
    }

    [Fact]
    public void Scheduled_post_keeps_its_publish_time_and_video_keeps_its_files()
    {
        var asset = JsonNode.Parse("""
            { "status": "SCHEDULED", "type": "VIDEO", "publish_at": "2026-01-01T00:00:00Z", "videos": [ { "id": "v1" }, { "id": "v2" } ] }
            """);

        var body = AssetBodies.FromAsset(asset, "de");

        Assert.Equal("2026-01-01T00:00:00Z", body.Str("publish_at"));
        Assert.Equal("de", body.Str("primary_language")); // falls back to the configured language
        Assert.Null(body["asset_live_streams"]);
        Assert.Equal("""["v1","v2"]""", body["video_ids"]!.ToJsonString());
    }

    [Fact]
    public void Building_a_body_leaves_the_api_answer_untouched()
    {
        var asset = JsonNode.Parse("""{ "status": "DRAFT", "type": "LIVESTREAM", "monetizations": [ { "a": 1 } ], "live_streams": [ { "live_stream_id": "i", "audio_languages": ["de"] } ] }""")!;
        var before = asset.ToJsonString();

        var body = AssetBodies.FromAsset(asset, "de");
        body["monetizations"]!.AsArray().Clear();

        Assert.Equal(before, asset.ToJsonString());
    }

    [Theory]
    [InlineData("too short", "A description.")]
    [InlineData("A proper title", "short")]
    public void Texts_outside_the_platform_limits_are_rejected(string title, string description) =>
        Assert.Throws<SetvException>(() => AssetBodies.CheckLengths(title, description));

    [Fact]
    public void Length_counts_characters_not_utf16_units()
    {
        AssetBodies.CheckLengths(null, null);
        AssetBodies.CheckLengths("Zehn Zeichen", new string('ä', AssetBodies.DescriptionMax));
        AssetBodies.CheckLengths(null, string.Concat(Enumerable.Repeat("🏀", AssetBodies.DescriptionMax)));
        Assert.Throws<SetvException>(() => AssetBodies.CheckLengths(null, new string('a', AssetBodies.DescriptionMax + 1)));
    }
}
