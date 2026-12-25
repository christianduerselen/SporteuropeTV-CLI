using System.CommandLine;
using System.Text.Json.Nodes;
using SporteuropeTV.Cli.Api;

namespace SporteuropeTV.Cli.Commands;

/// <summary>
/// Commands that change something: create, update, publish, unpublish, delete. All of them are a dry run unless
/// --yes is given, so that nothing reaches the channel by accident.
/// </summary>
internal static class WriteCommands
{
    private const string EditUrl = SporteuropeClient.Site + "/profil/einstellungen/creator/medien/";
    private const string StartHelp = "Start of the broadcast, in the time zone of --time-zone or the configured time-zone, else of this computer. A time with an offset (\"2026-11-29T15:45+01:00\") is taken as is.";

    public static Command Create()
    {
        var title = new Option<string>("--title") { Description = "Title of the post.", Required = true };
        var description = DescriptionOption();
        var descriptionFile = DescriptionFileOption();
        var start = new Option<string>("--start") { Description = StartHelp + " E.g. \"2026-11-29 15:45\".", Required = true };
        var image = ImageOption();
        var livestream = new Option<string?>("--livestream") { Description = "Name or id of the stream input (see \"setv livestreams\"). Defaults to the configured default-livestream." };

        var command = new Command("create", "Create a livestream post as a draft.") { title, description, descriptionFile, start, image, livestream, CommandSupport.Yes, CommandSupport.JsonResult };
        command.SetAction((parse, _) => CommandSupport.WithSessionAsync(parse, async (session, settings) =>
        {
            var titleText = parse.GetRequiredValue(title);
            var descriptionText = ReadDescription(parse.GetValue(description), parse.GetValue(descriptionFile))
                ?? throw new SetvException("Description is missing (--description or --description-file).");
            AssetBodies.CheckLengths(titleText, descriptionText);
            var imagePath = ExistingImage(parse.GetValue(image));
            var startUtc = TimeFormat.ToApiUtc(parse.GetRequiredValue(start));
            var livestreamId = await ResolveLivestreamAsync(session, parse.GetValue(livestream) ?? settings.DefaultLivestream);

            if (!parse.GetValue(CommandSupport.Yes))
            {
                var preview = AssetBodies.NewLivestreamDraft(session.Language, titleText, descriptionText, livestreamId, startUtc,
                    imagePath is null ? null : "<uploaded on create>");
                if (AsJson(parse))
                {
                    var planned = new JsonObject { ["name"] = titleText, ["content_start_date"] = startUtc };
                    PrintResult(Result("create", dryRun: true, changed: false, planned, request: preview));
                    return;
                }
                Console.WriteLine("DRY RUN - nothing was created. With --yes this draft is created:\n");
                Console.WriteLine(preview.ToPrettyJson());
                Console.WriteLine($"\nStart: {TimeFormat.ToDisplayWithZone(startUtc)} | image: {imagePath ?? "-"}");
                return;
            }

            var imageId = imagePath is null ? null : await session.UploadImageAsync(imagePath);
            var body = AssetBodies.NewLivestreamDraft(session.Language, titleText, descriptionText, livestreamId, startUtc, imageId);
            var created = (await session.CallAsync("POST", "frontend/personal/assets", body)).Unwrap("data");
            if (AsJson(parse))
            {
                PrintResult(Result("create", dryRun: false, changed: true, created));
                return;
            }
            Console.WriteLine($"Draft created: {created.Str("id")} | {created.Str("status")} | {created.Str("name")}");
            Console.WriteLine($"Start: {TimeFormat.ToDisplayWithZone(created.Str("content_start_date") ?? startUtc)}");
            Console.WriteLine($"Edit: {EditUrl}{created.Str("id")}");
        }));
        return command;
    }

    public static Command Update()
    {
        var id = CommandSupport.AssetId();
        var title = new Option<string?>("--title") { Description = "New title." };
        var description = DescriptionOption();
        var descriptionFile = DescriptionFileOption();
        var start = new Option<string?>("--start") { Description = "New start. " + StartHelp };
        var image = ImageOption();
        var allowPublished = new Option<bool>("--allow-published") { Description = "Also change a post that is not a draft, i.e. one the audience can already see." };

        var command = new Command("update", "Change title, description, start or image of a post.") { id, title, description, descriptionFile, start, image, allowPublished, CommandSupport.Yes, CommandSupport.JsonResult };
        command.SetAction((parse, _) => CommandSupport.WithSessionAsync(parse, async (session, _) =>
        {
            var assetId = parse.GetRequiredValue(id);
            var asset = await session.AssetAsync(assetId);
            if (asset.Str("status") != "DRAFT" && !parse.GetValue(allowPublished))
                throw new SetvException($"The post has status {asset.Str("status")}. Posts that are not drafts are only changed with --allow-published.");

            var body = AssetBodies.FromAsset(asset, session.Language);
            var language = body.Str("primary_language")!;
            var titleText = NullIfEmpty(parse.GetValue(title));
            var descriptionText = ReadDescription(parse.GetValue(description), parse.GetValue(descriptionFile));
            AssetBodies.CheckLengths(titleText, descriptionText);
            var imagePath = ExistingImage(parse.GetValue(image));

            var changes = new List<string>();
            if (titleText is not null) { body["name_i18n"]![language] = titleText; changes.Add("title"); }
            if (descriptionText is not null) { body["description_i18n"]![language] = descriptionText; changes.Add("description"); }
            if (NullIfEmpty(parse.GetValue(start)) is { } startText) { body["content_start_date"] = TimeFormat.ToApiUtc(startText); changes.Add("start"); }
            if (imagePath is not null) changes.Add("image");
            if (changes.Count == 0) throw new SetvException("No change given.");

            if (!parse.GetValue(CommandSupport.Yes))
            {
                if (AsJson(parse))
                {
                    PrintResult(Result("update", dryRun: true, changed: false, asset, changes: changes, request: body));
                    return;
                }
                Console.WriteLine($"DRY RUN - nothing was changed. With --yes these are changed: {string.Join(", ", changes)}\n");
                Console.WriteLine(body.ToPrettyJson());
                if (changes.Contains("start")) Console.WriteLine($"\nStart: {TimeFormat.ToDisplayWithZone(body.Str("content_start_date"))}");
                return;
            }

            if (imagePath is not null) body["image_id_i18n"]![language] = await session.UploadImageAsync(imagePath);
            var updated = (await session.CallAsync("PUT", $"frontend/personal/assets/{Uri.EscapeDataString(assetId)}", body)).Unwrap("data");
            if (AsJson(parse))
            {
                PrintResult(Result("update", dryRun: false, changed: true, updated, changes: changes));
                return;
            }
            Console.WriteLine($"Updated: {string.Join(", ", changes)} | {updated.Str("id") ?? assetId} | {updated.Str("status")} | {updated.Str("name")}");
            if (changes.Contains("start")) Console.WriteLine($"Start: {TimeFormat.ToDisplayWithZone(updated.Str("content_start_date") ?? body.Str("content_start_date"))}");
        }));
        return command;
    }

    public static Command Publish() => SetStatus("publish", "Publish a draft (status PUBLISHED).", "PUBLISHED");

    public static Command Unpublish() => SetStatus("unpublish", "Take a post back to draft (status DRAFT).", "DRAFT");

    public static Command Delete()
    {
        var id = CommandSupport.AssetId();
        var allowPublished = new Option<bool>("--allow-published") { Description = "Also delete a post that is not a draft, i.e. one the audience can already see." };
        var command = new Command("delete", "Delete a post. This cannot be undone.") { id, allowPublished, CommandSupport.Yes, CommandSupport.JsonResult };
        command.SetAction((parse, _) => CommandSupport.WithSessionAsync(parse, async (session, _) =>
        {
            var assetId = parse.GetRequiredValue(id);
            var asset = await session.AssetAsync(assetId);
            var status = asset.Str("status");
            if (asset.Flag("currently_live"))
                throw new SetvException("The post is live right now. It is not deleted.");
            if (status != "DRAFT" && !parse.GetValue(allowPublished))
                throw new SetvException($"The post has status {status}. Posts that are not drafts are only deleted with --allow-published.");

            var summary = $"{asset.Str("id") ?? assetId} | {status} | {TimeFormat.ToLocalDisplay(asset.Str("content_start_date"))} | {asset.Str("name")}";
            if (!parse.GetValue(CommandSupport.Yes))
            {
                if (AsJson(parse))
                {
                    PrintResult(Result("delete", dryRun: true, changed: false, asset));
                    return;
                }
                Console.WriteLine("DRY RUN - nothing was deleted. With --yes this post is deleted for good:");
                Console.WriteLine(summary);
                return;
            }

            await session.CallAsync("DELETE", $"frontend/personal/assets/{Uri.EscapeDataString(assetId)}");
            // Seen on the real site: the post is still returned for some seconds after the deletion was confirmed.
            const string stillListed = "The platform may still list the post for a few seconds.";
            if (AsJson(parse))
            {
                PrintResult(Result("delete", dryRun: false, changed: true, asset, deleted: true, note: stillListed));
                return;
            }
            Console.WriteLine($"Deleted: {summary}");
            Console.WriteLine(stillListed);
        }));
        return command;
    }

    private static Command SetStatus(string name, string description, string target)
    {
        var id = CommandSupport.AssetId();
        var command = new Command(name, description) { id, CommandSupport.Yes, CommandSupport.JsonResult };
        command.SetAction((parse, _) => CommandSupport.WithSessionAsync(parse, async (session, _) =>
        {
            var assetId = parse.GetRequiredValue(id);
            var asset = await session.AssetAsync(assetId);
            var current = asset.Str("status");
            if (current == target)
            {
                if (AsJson(parse))
                    PrintResult(Result(name, parse.GetValue(CommandSupport.Yes) is false, changed: false, asset, previousStatus: current, note: $"The post already has status {target}."));
                else
                    Console.WriteLine($"The post already has status {target} | {asset.Str("name")}");
                return;
            }
            if (asset.Flag("currently_live"))
                throw new SetvException("The post is live right now. The status is not changed.");

            var body = AssetBodies.FromAsset(asset, session.Language);
            body["status"] = target;
            body["publish_at"] = null;
            if (!parse.GetValue(CommandSupport.Yes))
            {
                if (AsJson(parse))
                {
                    PrintResult(Result(name, dryRun: true, changed: false, asset, previousStatus: current, request: body));
                    return;
                }
                Console.WriteLine($"DRY RUN - nothing was changed. With --yes the status changes from {current} to {target}:\n");
                Console.WriteLine(body.ToPrettyJson());
                return;
            }

            var updated = (await session.CallAsync("PUT", $"frontend/personal/assets/{Uri.EscapeDataString(assetId)}", body)).Unwrap("data");
            if (AsJson(parse))
            {
                PrintResult(Result(name, dryRun: false, changed: true, updated, previousStatus: current));
                return;
            }
            Console.WriteLine($"Status {current} -> {updated.Str("status")} | {updated.Str("id") ?? assetId} | {updated.Str("name")}");
        }));
        return command;
    }

    /// <summary>
    /// What a writing command prints with --json. The fields describe the post as it is on the platform
    /// after the command: in a dry run that is the unchanged post (for "create": what was entered), and
    /// "request" holds what --yes would send. "changed" is the one field that says whether the platform
    /// was touched.
    /// </summary>
    internal static JsonObject Result(string command, bool dryRun, bool changed, JsonNode? post,
        string? previousStatus = null, IReadOnlyList<string>? changes = null, JsonNode? request = null,
        bool deleted = false, string? note = null)
    {
        var id = post.Str("id");
        var start = post.Str("content_start_date");
        var result = new JsonObject
        {
            ["command"] = command,
            ["dry_run"] = dryRun,
            ["changed"] = changed,
            ["id"] = id,
            ["status"] = deleted ? null : post.Str("status"),
            ["title"] = post.Str("name"),
            ["start"] = start,
            ["start_local"] = TimeFormat.ToIsoInZone(start),
            ["time_zone"] = TimeFormat.ZoneName,
        };
        if (previousStatus is not null) result["previous_status"] = previousStatus;
        if (changes is not null) result["changes"] = new JsonArray(changes.Select(c => (JsonNode?)c).ToArray());
        if (deleted) result["deleted"] = true;
        if (id is not null && !deleted) result["edit_url"] = EditUrl + id;
        if (note is not null) result["note"] = note;
        if (request is not null) result["request"] = Secrets.Scrub(request);
        return result;
    }

    private static bool AsJson(ParseResult parse) => parse.GetValue(CommandSupport.JsonResult);

    private static void PrintResult(JsonObject result) => Console.WriteLine(result.ToPrettyJson());

    /// <summary>
    /// Id of the stream input called <paramref name="wanted"/> (name or id). Without a wish the only input
    /// of the channel is used; several inputs need a choice.
    /// </summary>
    internal static string PickLivestream(IReadOnlyList<JsonNode?> inputs, string? wanted)
    {
        var available = string.Join(", ", inputs.Select(i => i.Str("name") ?? "?"));
        if (wanted is null)
        {
            if (inputs.Count == 1 && inputs[0].Str("id") is { } only) return only;
            throw new SetvException(inputs.Count == 0
                ? "The channel has no stream input. Create one on sporteurope.tv first."
                : $"The channel has several stream inputs. Choose one with --livestream, or set a default: setv config set default-livestream <name>\nAvailable: {available}");
        }
        foreach (var input in inputs)
            if ((input.Str("name") == wanted || input.Str("id") == wanted) && input.Str("id") is { } id)
                return id;
        throw new SetvException($"Stream input \"{wanted}\" not found. Available: {available}");
    }

    private static async Task<string> ResolveLivestreamAsync(SporteuropeClient session, string? wanted) =>
        PickLivestream(await session.LivestreamsAsync(), NullIfEmpty(wanted));

    private static Option<string?> DescriptionOption() => new("--description") { Description = "Description text." };

    private static Option<string?> DescriptionFileOption() => new("--description-file") { Description = "UTF-8 text file with the description. Takes precedence over --description." };

    private static Option<string?> ImageOption() => new("--image") { Description = "Image file for the post (JPEG, PNG or WebP)." };

    private static string? ReadDescription(string? text, string? file)
    {
        if (NullIfEmpty(file) is { } path)
        {
            if (!File.Exists(path)) throw new SetvException($"Description file not found: {path}");
            return NullIfEmpty(File.ReadAllText(path).Trim());
        }
        return NullIfEmpty(text);
    }

    private static string? ExistingImage(string? path)
    {
        if (NullIfEmpty(path) is not { } file) return null;
        return File.Exists(file) ? file : throw new SetvException($"Image not found: {file}");
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;
}
