using System.Text.Json.Nodes;
using SporteuropeTV.Cli;
using SporteuropeTV.Cli.Api;
using SporteuropeTV.Cli.Commands;

namespace Setv.Tests;

public class SecretsTests
{
    [Fact]
    public void Secret_looking_text_values_are_hidden_at_any_depth()
    {
        var node = JsonNode.Parse("""
            {
              "name": "court", "stream_key": "abc", "PIN": "1234", "pinned": "stays",
              "nested": [ { "srt_passphrase": "p", "api_token": "t", "token_count": 3, "password": null } ]
            }
            """);

        var scrubbed = Secrets.Scrub(node);

        var expected = JsonNode.Parse(
            """{"name":"court","stream_key":"<hidden>","PIN":"<hidden>","pinned":"stays","nested":[{"srt_passphrase":"<hidden>","api_token":"<hidden>","token_count":3,"password":null}]}""");
        Assert.True(JsonNode.DeepEquals(expected, scrubbed), scrubbed.ToPrettyJson());
        Assert.Equal("abc", node.Str("stream_key")); // the original is not changed
    }
}

public class LivestreamChoiceTests
{
    private static readonly JsonNode?[] Two =
    [
        JsonNode.Parse("""{ "id": "id-1", "name": "court" }"""),
        JsonNode.Parse("""{ "id": "id-2", "name": "gym" }"""),
    ];

    [Theory]
    [InlineData("gym", "id-2")]
    [InlineData("id-1", "id-1")]
    public void Input_is_found_by_name_or_id(string wanted, string expected) =>
        Assert.Equal(expected, WriteCommands.PickLivestream(Two, wanted));

    [Fact]
    public void The_only_input_needs_no_choice() =>
        Assert.Equal("id-1", WriteCommands.PickLivestream([Two[0]], null));

    [Fact]
    public void Several_inputs_need_a_choice()
    {
        var error = Assert.Throws<SetvException>(() => WriteCommands.PickLivestream(Two, null));
        Assert.Contains("court, gym", error.Message);
    }

    [Fact]
    public void Unknown_input_is_rejected_with_the_available_names()
    {
        var error = Assert.Throws<SetvException>(() => WriteCommands.PickLivestream(Two, "hall"));
        Assert.Contains("court, gym", error.Message);
    }
}

public class ConfigTests
{
    [Fact]
    public void Values_are_set_and_reset()
    {
        var settings = ConfigCommand.Apply(new Settings(), "default-livestream", "court");
        settings = ConfigCommand.Apply(settings, "language", "en");
        Assert.Equal(("court", "en"), (settings.DefaultLivestream, settings.Language));

        settings = ConfigCommand.Apply(settings, "language", null);
        settings = ConfigCommand.Apply(settings, "default-livestream", null);
        Assert.Equal(new Settings(), settings);
    }

    [Fact]
    public void Time_zone_is_checked_when_it_is_set()
    {
        Assert.Equal("Europe/Berlin", ConfigCommand.Apply(new Settings(), "time-zone", " Europe/Berlin ").TimeZone);
        Assert.Throws<SetvException>(() => ConfigCommand.Apply(new Settings(), "time-zone", "Europe/Jena"));
        Assert.Null(ConfigCommand.Apply(new Settings { TimeZone = "UTC" }, "time-zone", null).TimeZone);
    }
    [Fact]
    public void Unknown_language_is_rejected() =>
        Assert.Throws<SetvException>(() => ConfigCommand.Apply(new Settings(), "language", "es"));
}
