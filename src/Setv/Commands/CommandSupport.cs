using System.CommandLine;
using SporteuropeTV.Cli.Api;

namespace SporteuropeTV.Cli.Commands;

/// <summary>Options and plumbing shared by the commands.</summary>
internal static class CommandSupport
{
    public static readonly Option<string?> Language = CreateLanguageOption();

    public static readonly Option<string?> TimeZone = new("--time-zone")
    {
        Description = "Time zone start times are entered and shown in, e.g. Europe/Berlin. Defaults to the configured time-zone, else to the zone of this computer.",
        Recursive = true,
    };

    public static readonly Option<bool> Json = new("--json")
    {
        Description = "Print the API answer as JSON (stream keys and other secrets are hidden).",
    };

    /// <summary>--json of the writing commands, which print a result of their own instead of an API answer.</summary>
    public static readonly Option<bool> JsonResult = new("--json")
    {
        Description = "Print the result as JSON: id, status, start, and whether anything was changed or it was a dry run.",
    };

    public static readonly Option<bool> Yes = new("--yes", "-y")
    {
        Description = "Really send the change. Without it the command is a dry run that only shows what would be sent.",
    };

    public static Argument<string> AssetId() => new("id") { Description = "Id of the post, as shown by \"setv list\"." };

    /// <summary>Stored settings, with the command line taking precedence.</summary>
    public static Settings ResolveSettings(ParseResult parse)
    {
        var settings = Settings.Load();
        if (parse.GetValue(Language) is { } language) settings = settings with { Language = language };
        if (parse.GetValue(TimeZone) is { } zone) settings = settings with { TimeZone = zone };
        if (!string.IsNullOrWhiteSpace(settings.TimeZone)) TimeFormat.UseZone(settings.TimeZone);
        return settings;
    }

    /// <summary>
    /// Runs <paramref name="action"/> with the stored session. If there is none, or it has expired, the
    /// client signs in by itself when sign-in data is configured.
    /// </summary>
    public static async Task<int> WithSessionAsync(ParseResult parse, Func<SporteuropeClient, Settings, Task> action)
    {
        var settings = ResolveSettings(parse);
        using var session = new SporteuropeClient(settings, SessionStore.Default, new CredentialProvider(settings));
        await action(session, settings);
        return ExitCodes.Ok;
    }

    private static Option<string?> CreateLanguageOption()
    {
        var option = new Option<string?>("--language", "-l")
        {
            Description = "Content language (de, en, it, fr). Defaults to the configured language.",
            Recursive = true,
        };
        option.AcceptOnlyFromAmong(AssetBodies.Languages);
        return option;
    }
}
