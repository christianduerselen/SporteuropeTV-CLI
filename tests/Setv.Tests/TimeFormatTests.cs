using SporteuropeTV.Cli;

namespace Setv.Tests;

public class TimeFormatTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    [Theory]
    [InlineData("2026-11-29 15:45", "2026-11-29T14:45:00.000Z")] // winter time, UTC+1
    [InlineData("29.11.2026 15:45", "2026-11-29T14:45:00.000Z")]
    [InlineData("2026-11-29T15:45", "2026-11-29T14:45:00.000Z")]
    [InlineData("2026-07-04 9:05", "2026-07-04T07:05:00.000Z")]  // summer time, UTC+2
    [InlineData("  2026-01-01 00:30 ", "2025-12-31T23:30:00.000Z")]
    public void Local_time_is_sent_as_utc(string input, string expected) =>
        Assert.Equal(expected, TimeFormat.ToApiUtc(input, Berlin));

    [Theory]
    [InlineData("2026-11-29T15:45+01:00", "2026-11-29T14:45:00.000Z")]
    [InlineData("2026-11-29T14:45Z", "2026-11-29T14:45:00.000Z")]
    [InlineData("2026-11-29T09:45-05:00", "2026-11-29T14:45:00.000Z")]
    public void Time_with_offset_ignores_the_local_zone(string input, string expected) =>
        Assert.Equal(expected, TimeFormat.ToApiUtc(input, Berlin));

    [Theory]
    [InlineData("tomorrow")]
    [InlineData("2026-11-29")]
    [InlineData("2026-13-01 10:00")]
    [InlineData("2026-03-29 02:30")] // skipped by the change to summer time
    public void Unreadable_time_is_rejected(string input) =>
        Assert.Throws<SetvException>(() => TimeFormat.ToApiUtc(input, Berlin));

    [Fact]
    public void Api_time_is_shown_in_local_time() =>
        Assert.Equal("Sun 2026-11-29 15:45", TimeFormat.ToLocalDisplay("2026-11-29T14:45:00.000000Z", Berlin));

    [Theory]
    [InlineData(null, "-")]
    [InlineData("", "-")]
    [InlineData("soon", "soon")]
    public void Missing_or_odd_api_time_is_shown_as_is(string? input, string expected) =>
        Assert.Equal(expected, TimeFormat.ToLocalDisplay(input, Berlin));
}
