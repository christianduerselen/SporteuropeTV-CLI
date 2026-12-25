using Microsoft.Playwright;

namespace SporteuropeTV.Cli.Api;

/// <summary>Opens the browser profile that holds the signed-in session.</summary>
internal static class BrowserProfile
{
    public const string Site = "https://sporteurope.tv";
    public const string Api = "https://api.sporteurope.tv/api";

    /// <summary>
    /// Starts the configured browser on the session profile. Falls back to Playwright's bundled Chromium
    /// when the configured browser is not installed.
    /// </summary>
    public static async Task<IBrowserContext> LaunchAsync(IPlaywright playwright, Settings settings, bool headless)
    {
        var channel = settings.Browser is "" or "chromium" ? null : settings.Browser;
        try
        {
            return await playwright.Chromium.LaunchPersistentContextAsync(AppPaths.Profile, Options(channel));
        }
        catch (PlaywrightException configuredBrowserError) when (channel is not null)
        {
            try
            {
                return await playwright.Chromium.LaunchPersistentContextAsync(AppPaths.Profile, Options(null));
            }
            catch (PlaywrightException)
            {
                // The first error names the real cause (e.g. a profile locked by an open login window).
                throw configuredBrowserError;
            }
        }

        BrowserTypeLaunchPersistentContextOptions Options(string? browserChannel)
        {
            var options = new BrowserTypeLaunchPersistentContextOptions
            {
                Channel = browserChannel,
                Headless = headless,
                Locale = Locale(settings.Language),
            };
            if (!headless)
            {
                options.ViewportSize = ViewportSize.NoViewport;
                options.Args = ["--start-maximized"];
            }
            return options;
        }
    }

    private static string Locale(string language) => language switch
    {
        "en" => "en-GB",
        "it" => "it-IT",
        "fr" => "fr-FR",
        _ => "de-DE",
    };
}
