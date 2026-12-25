using System.CommandLine;
using System.Text.Json.Nodes;
using SporteuropeTV.Cli.Api;

namespace SporteuropeTV.Cli.Commands;

/// <summary>Commands that only read: whoami, list, show, livestreams.</summary>
internal static class ReadCommands
{
    private const int PageSize = 36; // what the web app requests

    public static Command WhoAmI()
    {
        var command = new Command("whoami", "Show the account and channel of the session.") { CommandSupport.Json };
        command.SetAction((parse, _) => CommandSupport.WithSessionAsync(parse, async (session, _) =>
        {
            var user = await session.UserAsync();
            if (parse.GetValue(CommandSupport.Json))
            {
                Console.WriteLine(Secrets.Scrub(user).ToPrettyJson());
                return;
            }
            var profile = user.At("profile");
            Console.WriteLine($"Account: {user.Str("name")}");
            Console.WriteLine($"Channel: {profile.Str("name")} | {SporteuropeClient.Site}/{profile.Str("slug")} | id: {profile.Str("id")} | verified: {profile.Str("verified")}");
        }));
        return command;
    }

    public static Command List()
    {
        var status = new Option<string?>("--status") { Description = "Only posts with this status: DRAFT, PUBLISHED or SCHEDULED." };
        var type = new Option<string?>("--type") { Description = "Only posts of this type: LIVESTREAM or VIDEO." };
        var upcoming = new Option<bool>("--upcoming") { Description = "Only posts whose start lies in the future." };
        var limit = new Option<int>("--limit") { Description = "Maximum number of posts to show.", DefaultValueFactory = _ => 20 };
        var maxPages = new Option<int>("--max-pages") { Description = $"Maximum number of result pages ({PageSize} posts each) to read.", DefaultValueFactory = _ => 5 };

        var command = new Command("list", "List the posts of the channel, newest first.") { status, type, upcoming, limit, maxPages, CommandSupport.Json };
        command.SetAction((parse, _) => CommandSupport.WithSessionAsync(parse, async (session, _) =>
        {
            var wantedStatus = parse.GetValue(status)?.ToUpperInvariant();
            var wantedType = parse.GetValue(type)?.ToUpperInvariant();
            var onlyUpcoming = parse.GetValue(upcoming);
            var max = parse.GetValue(limit);
            var pages = parse.GetValue(maxPages);

            var rows = new List<JsonNode?>();
            var now = DateTimeOffset.UtcNow;
            var pagesRead = 0;
            for (var page = 1; page <= pages && rows.Count < max; page++)
            {
                var answer = await session.CallAsync("GET", "frontend/personal/assets",
                    query: new Dictionary<string, object> { ["page"] = page, ["per_page"] = PageSize });
                pagesRead++;
                foreach (var asset in answer.At("data").Items())
                {
                    if (wantedStatus is not null && asset.Str("status") != wantedStatus) continue;
                    if (wantedType is not null && asset.Str("type") != wantedType) continue;
                    if (onlyUpcoming && !(TimeFormat.TryParseApi(asset.Str("content_start_date"), out var start) && start >= now)) continue;
                    rows.Add(asset);
                }
                if (page >= (answer.At("meta").Int("last_page") ?? page)) break;
            }
            if (rows.Count > max) rows.RemoveRange(max, rows.Count - max);

            if (parse.GetValue(CommandSupport.Json))
            {
                Console.WriteLine(new JsonArray(rows.Select(Secrets.Scrub).ToArray()).ToPrettyJson());
                return;
            }
            foreach (var asset in rows)
                Console.WriteLine($"{TimeFormat.ToLocalDisplay(asset.Str("content_start_date")),-20} {asset.Str("status"),-10} {asset.Str("type"),-10} {asset.Str("id")}  {asset.Str("name")}");
            Console.WriteLine($"({rows.Count} posts, {pagesRead} page(s) read, times in {TimeFormat.ZoneName})");
        }));
        return command;
    }

    public static Command Show()
    {
        var id = CommandSupport.AssetId();
        var command = new Command("show", "Show the details of a post (without stream keys).") { id, CommandSupport.Json };
        command.SetAction((parse, _) => CommandSupport.WithSessionAsync(parse, async (session, _) =>
        {
            var asset = await session.AssetAsync(parse.GetRequiredValue(id));
            if (parse.GetValue(CommandSupport.Json))
            {
                Console.WriteLine(Secrets.Scrub(asset).ToPrettyJson());
                return;
            }
            var language = AssetBodies.PrimaryLanguage(asset, session.Language);
            Console.WriteLine($"Title:       {asset.Str("name")}");
            Console.WriteLine($"Id / slug:   {asset.Str("id")} / {asset.Str("slug")}");
            Console.WriteLine($"Status/type: {asset.Str("status")} / {asset.Str("type")}");
            Console.WriteLine($"Start:       {TimeFormat.ToDisplayWithZone(asset.Str("content_start_date"))}");
            Console.WriteLine($"Tags:        {string.Join(", ", asset.At("tags").Items().Select(t => t.Str("name")))}");
            Console.WriteLine($"Image id:    {asset.At("image_id_i18n").Str(language) ?? "-"}");
            foreach (var link in asset.At("live_streams").Items())
            {
                var input = link.At("livestream");
                Console.WriteLine($"Stream:      {input.Str("name")} | id: {link.Str("live_stream_id")} | connected: {input.Str("is_connected")} | status: {input.Str("mux_status")}");
            }
            Console.WriteLine($"Link:        {SporteuropeClient.Site}/{asset.At("profile").Str("slug")}/{asset.Str("slug")}");
            Console.WriteLine("Description:");
            Console.WriteLine(asset.At("description_i18n").Str(language) ?? "");
        }));
        return command;
    }

    public static Command Livestreams()
    {
        var command = new Command("livestreams", "List the stream inputs of the channel (name, id, state; without keys).") { CommandSupport.Json };
        command.SetAction((parse, _) => CommandSupport.WithSessionAsync(parse, async (session, _) =>
        {
            var inputs = await session.LivestreamsAsync();
            if (parse.GetValue(CommandSupport.Json))
            {
                Console.WriteLine(new JsonArray(inputs.Select(Secrets.Scrub).ToArray()).ToPrettyJson());
                return;
            }
            foreach (var input in inputs)
                Console.WriteLine($"{input.Str("name"),-24} {input.Str("id")}  permanent={input.Str("permanent")} connected={input.Str("is_connected")} status={input.Str("mux_status")} ingest={input.Str("input_url")}");
        }));
        return command;
    }

    public static Command Devices()
    {
        var command = new Command("devices", "List the devices (sessions) signed in to the account and the account's device limit.") { CommandSupport.Json };
        command.SetAction((parse, _) => CommandSupport.WithSessionAsync(parse, async (session, _) =>
        {
            var answer = await session.DevicesAsync();
            if (parse.GetValue(CommandSupport.Json))
            {
                Console.WriteLine(Secrets.Scrub(answer).ToPrettyJson());
                return;
            }
            var devices = Device.Parse(answer);
            foreach (var device in devices)
                Console.WriteLine(device.Describe() + (device.IsCurrent ? "  <- this session" : ""));
            Console.WriteLine($"({devices.Count} of {answer.Str("device_limit") ?? "?"} devices in use)");
        }));
        return command;
    }
}
