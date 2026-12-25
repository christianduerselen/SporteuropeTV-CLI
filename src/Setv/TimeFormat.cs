using System.Globalization;

namespace SporteuropeTV.Cli;

/// <summary>
/// Start times: entered and shown in one time zone, exchanged with the API in UTC. The zone is the
/// configured one (setting time-zone, option --time-zone), else the zone of this computer.
/// </summary>
internal static class TimeFormat
{
    private static readonly string[] LocalFormats =
    [
        "yyyy-MM-dd H:mm", "yyyy-MM-dd'T'H:mm", "d.M.yyyy H:mm",
    ];

    /// <summary>The zone times are entered and shown in. Changed only by <see cref="UseZone"/>.</summary>
    public static TimeZoneInfo Zone { get; private set; } = TimeZoneInfo.Local;

    /// <summary>The name of <see cref="Zone"/> as the user gave it, which is not always the name the system has for it.</summary>
    public static string ZoneName { get; private set; } = TimeZoneInfo.Local.Id;

    /// <summary>Makes the zone with this name the one times are entered and shown in. Called once at startup.</summary>
    public static void UseZone(string name)
    {
        Zone = FindZone(name);
        ZoneName = name.Trim();
    }

    /// <summary>The time zone with this name, e.g. "Europe/Berlin" or "UTC".</summary>
    public static TimeZoneInfo FindZone(string name)
    {
        try
        {
            // The system alone does not do: Windows has its own zone names and, in this build without
            // ICU, cannot translate "Europe/Berlin". TZConvert knows both kinds of names on every system.
            return TimeZoneConverter.TZConvert.GetTimeZoneInfo(name.Trim());
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new SetvException(
                $"Unknown time zone \"{name}\". Use a name such as Europe/Berlin or UTC. " +
                "On Linux the zones come from the system's time zone data (package tzdata).");
        }
    }

    /// <summary>
    /// "2026-11-29 15:45" or "29.11.2026 15:45" in the zone, or a time with an explicit offset
    /// ("2026-11-29T15:45+01:00", "...Z"), as the UTC timestamp the API expects.
    /// </summary>
    public static string ToApiUtc(string input, TimeZoneInfo? zone = null)
    {
        var text = input.Trim();
        DateTime utc;
        if (DateTime.TryParseExact(text, LocalFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            zone ??= Zone;
            if (zone.IsInvalidTime(local))
                throw new SetvException($"Start time {input} does not exist in time zone {zone.Id} (clock change).");
            utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone);
        }
        else if (HasOffset(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var withOffset))
        {
            utc = withOffset.UtcDateTime;
        }
        else
        {
            throw new SetvException(
                $"Cannot read start time \"{input}\". Expected a time such as \"2026-11-29 15:45\", or one with an offset such as \"2026-11-29T15:45+01:00\".");
        }
        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss'.000Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>A UTC timestamp of the API as time in the zone for display; "-" when there is none.</summary>
    public static string ToLocalDisplay(string? apiTime, TimeZoneInfo? zone = null)
    {
        if (string.IsNullOrEmpty(apiTime)) return "-";
        return TryParseApi(apiTime, out var time) ? ToLocalDisplay(time, zone) : apiTime;
    }

    public static string ToLocalDisplay(DateTimeOffset time, TimeZoneInfo? zone = null) =>
        TimeZoneInfo.ConvertTime(time, zone ?? Zone).ToString("ddd yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Like <see cref="ToLocalDisplay(string?, TimeZoneInfo?)"/>, and says which zone that is and how far it is
    /// from UTC at that moment: "Sun 2026-11-29 15:45 (Europe/Berlin, UTC+01:00)".
    /// </summary>
    public static string ToDisplayWithZone(string? apiTime, TimeZoneInfo? zone = null, string? zoneName = null)
    {
        if (!TryParseApi(apiTime, out var time)) return ToLocalDisplay(apiTime, zone);
        var name = zoneName ?? (zone is null ? ZoneName : zone.Id);
        zone ??= Zone;
        var offset = zone.GetUtcOffset(time);
        var sign = offset < TimeSpan.Zero ? '-' : '+';
        return $"{ToLocalDisplay(time, zone)} ({name}, UTC{sign}{offset.Duration():hh\\:mm})";
    }

    /// <summary>A UTC timestamp of the API as ISO 8601 time in the zone, "2026-11-29T15:45:00+01:00"; null when there is none.</summary>
    public static string? ToIsoInZone(string? apiTime, TimeZoneInfo? zone = null) =>
        TryParseApi(apiTime, out var time)
            ? TimeZoneInfo.ConvertTime(time, zone ?? Zone).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)
            : null;

    public static bool TryParseApi(string? apiTime, out DateTimeOffset time) =>
        DateTimeOffset.TryParse(apiTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time);

    private static bool HasOffset(string text)
    {
        var timePart = text.IndexOf('T');
        return timePart > 0 && (text.EndsWith('Z') || text.IndexOfAny(['+', '-'], timePart) > 0);
    }
}
