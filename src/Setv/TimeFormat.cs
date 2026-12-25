using System.Globalization;

namespace SporteuropeTV.Cli;

/// <summary>Start times: entered and shown in local time, exchanged with the API in UTC.</summary>
internal static class TimeFormat
{
    private static readonly string[] LocalFormats =
    [
        "yyyy-MM-dd H:mm", "yyyy-MM-dd'T'H:mm", "d.M.yyyy H:mm",
    ];

    /// <summary>
    /// "2026-11-29 15:45" or "29.11.2026 15:45" in local time, or a time with an explicit offset
    /// ("2026-11-29T15:45+01:00", "...Z"), as the UTC timestamp the API expects.
    /// </summary>
    public static string ToApiUtc(string input, TimeZoneInfo? zone = null)
    {
        var text = input.Trim();
        DateTime utc;
        if (DateTime.TryParseExact(text, LocalFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            zone ??= TimeZoneInfo.Local;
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
            throw new SetvException($"Cannot read start time \"{input}\". Expected local time such as \"2026-11-29 15:45\".");
        }
        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss'.000Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>A UTC timestamp of the API as local time for display; "-" when there is none.</summary>
    public static string ToLocalDisplay(string? apiTime, TimeZoneInfo? zone = null)
    {
        if (string.IsNullOrEmpty(apiTime)) return "-";
        return TryParseApi(apiTime, out var time) ? ToLocalDisplay(time, zone) : apiTime;
    }

    public static string ToLocalDisplay(DateTimeOffset time, TimeZoneInfo? zone = null) =>
        TimeZoneInfo.ConvertTime(time, zone ?? TimeZoneInfo.Local).ToString("ddd yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static bool TryParseApi(string? apiTime, out DateTimeOffset time) =>
        DateTimeOffset.TryParse(apiTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time);

    private static bool HasOffset(string text)
    {
        var timePart = text.IndexOf('T');
        return timePart > 0 && (text.EndsWith('Z') || text.IndexOfAny(['+', '-'], timePart) > 0);
    }
}
