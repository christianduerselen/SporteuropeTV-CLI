using System.Text.Json.Nodes;
using SporteuropeTV.Cli.Api;
using SporteuropeTV.Cli.Commands;

namespace Setv.Tests;

/// <summary>The JSON that the writing commands print with --json, which scripts and agents rely on.</summary>
public class WriteResultTests
{
    private static JsonNode Post(string status = "DRAFT") => JsonNode.Parse($$"""
        { "id": "post-1", "status": "{{status}}", "name": "Home vs. Away", "content_start_date": "2026-11-29T14:45:00.000000Z" }
        """)!;

    [Fact]
    public void A_change_reports_the_post_as_it_is_now()
    {
        var result = WriteCommands.Result("create", dryRun: false, changed: true, Post());

        Assert.Equal("create", result.Str("command"));
        Assert.False(result.Flag("dry_run"));
        Assert.True(result.Flag("changed"));
        Assert.Equal("post-1", result.Str("id"));
        Assert.Equal("DRAFT", result.Str("status"));
        Assert.Equal("Home vs. Away", result.Str("title"));
        Assert.Equal("2026-11-29T14:45:00.000000Z", result.Str("start"));
        Assert.EndsWith("/post-1", result.Str("edit_url"));
        Assert.Null(result.At("request"));
    }

    [Fact]
    public void Start_is_also_given_in_the_zone_of_the_tool()
    {
        var result = WriteCommands.Result("create", dryRun: false, changed: true, Post());

        // The zone depends on where the test runs; whatever it is, both fields name the same moment.
        Assert.Equal(DateTimeOffset.Parse(result.Str("start")!), DateTimeOffset.Parse(result.Str("start_local")!));
        Assert.False(string.IsNullOrEmpty(result.Str("time_zone")));
    }

    [Fact]
    public void A_dry_run_changes_nothing_and_carries_the_request()
    {
        var request = new JsonObject { ["status"] = "PUBLISHED", ["stream_key"] = "abc" };

        var result = WriteCommands.Result("publish", dryRun: true, changed: false, Post(), previousStatus: "DRAFT", request: request);

        Assert.True(result.Flag("dry_run"));
        Assert.False(result.Flag("changed"));
        Assert.Equal("DRAFT", result.Str("status"));
        Assert.Equal("DRAFT", result.Str("previous_status"));
        Assert.Equal("PUBLISHED", result.At("request").Str("status"));
        Assert.Equal(Secrets.Placeholder, result.At("request").Str("stream_key"));
    }

    [Fact]
    public void An_update_lists_what_it_changed()
    {
        var result = WriteCommands.Result("update", dryRun: false, changed: true, Post(), changes: ["title", "start"]);

        Assert.Equal(["title", "start"], result.At("changes").Items().Select(c => c!.GetValue<string>()));
    }

    [Fact]
    public void A_deleted_post_has_no_status_and_no_edit_link()
    {
        var result = WriteCommands.Result("delete", dryRun: false, changed: true, Post(), deleted: true, note: "may still be listed");

        Assert.True(result.Flag("deleted"));
        Assert.Equal("post-1", result.Str("id"));
        Assert.Null(result.At("status"));
        Assert.Null(result.At("edit_url"));
        Assert.Equal("may still be listed", result.Str("note"));
    }

    [Fact]
    public void A_planned_post_has_no_id_yet()
    {
        var planned = new JsonObject { ["name"] = "Home vs. Away", ["content_start_date"] = "2026-11-29T14:45:00.000Z" };

        var result = WriteCommands.Result("create", dryRun: true, changed: false, planned, request: new JsonObject());

        Assert.Null(result.At("id"));
        Assert.Null(result.At("status"));
        Assert.Null(result.At("edit_url"));
        Assert.Equal("Home vs. Away", result.Str("title"));
    }
}