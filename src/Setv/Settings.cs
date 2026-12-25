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

    /// <summary>The session cookies. Equivalent to account access.</summary>
    public static string SessionFile => Path.Combine(Home, "session.json");

    public static string ConfigFile => Path.Combine(Home, "config.json");
}

/// <summary>What to do when a sign-in is refused because the account's device limit is reached.</summary>
internal enum DeviceLimitPolicy
{
    /// <summary>Report it and leave the devices alone.</summary>
    Fail,

    /// <summary>Sign out the device that was used least recently and sign in again.</summary>
    ReplaceOldest,
}

/// <summary>User defaults, stored in <see cref="AppPaths.ConfigFile"/>.</summary>
internal sealed record Settings
{
    public const string FailOnDeviceLimit = "fail", ReplaceOldestOnDeviceLimit = "replace-oldest";

    /// <summary>Content language of the posts: the language new posts are written in and API answers are localized to.</summary>
    public string Language { get; init; } = "de";

    /// <summary>Name or id of the stream input used by "create" when --livestream is not given.</summary>
    public string? DefaultLivestream { get; init; }

    /// <summary>
    /// Time zone start times are entered and shown in, e.g. "Europe/Berlin". Without it the zone of this
    /// computer is used, which on a server is usually UTC.
    /// </summary>
    public string? TimeZone { get; init; }

    /// <summary>E-mail address of the account, for signing in without a prompt.</summary>
    public string? Email { get; init; }

    /// <summary>Command that prints the password (or a JSON item with it), e.g. a password manager's CLI.</summary>
    public string? CredentialCommand { get; init; }

    /// <summary>"fail" or "replace-oldest", see <see cref="DeviceLimitPolicy"/>.</summary>
    public string OnDeviceLimit { get; init; } = FailOnDeviceLimit;

    [JsonIgnore]
    public DeviceLimitPolicy DeviceLimitPolicy =>
        OnDeviceLimit == ReplaceOldestOnDeviceLimit ? DeviceLimitPolicy.ReplaceOldest : DeviceLimitPolicy.Fail;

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
