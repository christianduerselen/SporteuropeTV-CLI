using System.Text.Json;
using System.Text.Json.Serialization;

namespace SporteuropeTV.Cli;

/// <summary>Locations of everything the tool stores on this machine.</summary>
internal static class AppPaths
{
    /// <summary>Data directory. Override with the environment variable SETV_HOME.</summary>
    public static string Home
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("SETV_HOME");
            return !string.IsNullOrWhiteSpace(custom)
                ? custom
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "setv-cli");
        }
    }

    /// <summary>Browser profile that holds the signed-in session. Equivalent to account access.</summary>
    public static string Profile => Path.Combine(Home, "profile");

    public static string ConfigFile => Path.Combine(Home, "config.json");
}

/// <summary>User defaults, stored in <see cref="AppPaths.ConfigFile"/>.</summary>
internal sealed record Settings
{
    /// <summary>Content language of the posts: the language new posts are written in and API answers are localized to.</summary>
    public string Language { get; init; } = "de";

    /// <summary>Name or id of the stream input used by "create" when --livestream is not given.</summary>
    public string? DefaultLivestream { get; init; }

    /// <summary>Browser channel for the session profile ("chrome", "msedge", ...) or "chromium" for Playwright's bundled browser.</summary>
    public string Browser { get; init; } = "chrome";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static Settings Load()
    {
        var path = AppPaths.ConfigFile;
        if (!File.Exists(path)) return new Settings();
        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings();
        }
        catch (JsonException e)
        {
            throw new SetvException($"Config file {path} is not valid: {e.Message}");
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.Home);
        File.WriteAllText(AppPaths.ConfigFile, JsonSerializer.Serialize(this, Json));
    }
}
