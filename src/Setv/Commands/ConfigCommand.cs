using System.CommandLine;
using SporteuropeTV.Cli.Api;

namespace SporteuropeTV.Cli.Commands;

/// <summary>Shows and changes the stored defaults.</summary>
internal static class ConfigCommand
{
    private static readonly string[] Keys = ["language", "default-livestream", "time-zone", "email", "credential-command", "on-device-limit"];

    public static Command Create()
    {
        var command = new Command("config", "Show the stored defaults and where the tool keeps its data.");
        command.SetAction(_ => Show(Settings.Load()));

        var key = new Argument<string>("key") { Description = $"One of: {string.Join(", ", Keys)}." };
        key.AcceptOnlyFromAmong(Keys);
        var value = new Argument<string>("value") { Description = "New value." };
        var set = new Command("set", "Store a default.") { key, value };
        set.SetAction(parse =>
        {
            var updated = Apply(Settings.Load(), parse.GetRequiredValue(key), parse.GetRequiredValue(value));
            updated.Save();
            Show(updated);
        });

        var unsetKey = new Argument<string>("key") { Description = $"One of: {string.Join(", ", Keys)}." };
        unsetKey.AcceptOnlyFromAmong(Keys);
        var unset = new Command("unset", "Reset a default to its built-in value.") { unsetKey };
        unset.SetAction(parse =>
        {
            var updated = Apply(Settings.Load(), parse.GetRequiredValue(unsetKey), null);
            updated.Save();
            Show(updated);
        });

        command.Subcommands.Add(set);
        command.Subcommands.Add(unset);
        return command;
    }

    /// <summary>The settings with <paramref name="key"/> set to <paramref name="value"/>, or reset when the value is null.</summary>
    internal static Settings Apply(Settings settings, string key, string? value)
    {
        var defaults = new Settings();
        switch (key)
        {
            case "language":
                RequireOneOf(key, value, AssetBodies.Languages);
                return settings with { Language = value ?? defaults.Language };
            case "default-livestream":
                return settings with { DefaultLivestream = value };
            case "time-zone":
                // Looked up now, so that a typo fails here and not at the next create.
                if (value is not null) TimeFormat.FindZone(value);
                return settings with { TimeZone = value?.Trim() };
            case "email":
                return settings with { Email = value };
            case "credential-command":
                return settings with { CredentialCommand = value };
            case "on-device-limit":
                RequireOneOf(key, value, [Settings.FailOnDeviceLimit, Settings.ReplaceOldestOnDeviceLimit]);
                return settings with { OnDeviceLimit = value ?? defaults.OnDeviceLimit };
            default:
                throw new SetvException($"Unknown setting \"{key}\". Possible: {string.Join(", ", Keys)}.");
        }

        static void RequireOneOf(string key, string? value, string[] allowed)
        {
            if (value is not null && !allowed.Contains(value))
                throw new SetvException($"Unknown value \"{value}\" for {key}. Possible: {string.Join(", ", allowed)}.");
        }
    }

    private static void Show(Settings settings)
    {
        Console.WriteLine($"language:           {settings.Language}");
        Console.WriteLine($"default-livestream: {settings.DefaultLivestream ?? "-"}");
        Console.WriteLine($"time-zone:          {settings.TimeZone ?? $"- (zone of this computer: {TimeZoneInfo.Local.Id})"}");
        Console.WriteLine($"email:              {settings.Email ?? "-"}");
        Console.WriteLine($"credential-command: {settings.CredentialCommand ?? "-"}");
        Console.WriteLine($"on-device-limit:    {settings.OnDeviceLimit}");
        Console.WriteLine($"config file:        {AppPaths.ConfigFile}");
        Console.WriteLine($"session file:       {AppPaths.SessionFile}{(File.Exists(AppPaths.SessionFile) ? "" : " (none yet)")}");
    }
}
