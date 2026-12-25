using System.CommandLine;
using System.Diagnostics;
using Microsoft.Playwright;
using SporteuropeTV.Cli.Api;

namespace SporteuropeTV.Cli.Commands;

/// <summary>
/// Signing in happens by hand in a visible browser window. The tool only watches for the session to
/// appear; it never sees the password.
/// </summary>
internal static class LoginCommand
{
    public static Command Create()
    {
        var autoClose = new Option<bool>("--auto-close") { Description = "Close the browser window as soon as the sign-in is detected." };
        var command = new Command("login", "Open a browser window to sign in to sporteurope.tv by hand.") { autoClose };
        command.SetAction((parse, _) => RunAsync(CommandSupport.ResolveSettings(parse), parse.GetValue(autoClose)));
        return command;
    }

    private static async Task<int> RunAsync(Settings settings, bool autoClose)
    {
        Directory.CreateDirectory(AppPaths.Profile);
        using var playwright = await Playwright.CreateAsync();
        var context = await BrowserProfile.LaunchAsync(playwright, settings, headless: false);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Close += (_, _) => closed.TrySetResult();

        var page = context.Pages.Count > 0 ? context.Pages[0] : await context.NewPageAsync();
        try { await page.GotoAsync(BrowserProfile.Site + "/auth/login"); }
        catch (PlaywrightException) { /* the window stays usable, the address can be entered by hand */ }
        Console.WriteLine(autoClose
            ? "Please sign in in the browser window. It closes once the sign-in is detected ..."
            : "Please sign in in the browser window and close it afterwards ...");

        var signedIn = false;
        var watch = Stopwatch.StartNew();
        while (!closed.Task.IsCompleted)
        {
            await Task.WhenAny(closed.Task, Task.Delay(1500));
            if (closed.Task.IsCompleted || context.Pages.Count == 0) break;
            if (signedIn) continue;

            if (await IsSignedInAsync(context))
            {
                signedIn = true;
                Console.WriteLine($"Sign-in detected after {watch.Elapsed.TotalSeconds:0} s. " + (autoClose ? "Closing the window." : "You can close the window now."));
                if (autoClose) break;
            }
        }

        try { await context.CloseAsync(); }
        catch (PlaywrightException) { /* already closed by the user */ }

        if (signedIn)
        {
            Console.WriteLine("Window closed. Signed in.");
            return ExitCodes.Ok;
        }
        Console.Error.WriteLine("Window closed, but NO sign-in was detected.");
        return ExitCodes.NotSignedIn;
    }

    private static async Task<bool> IsSignedInAsync(IBrowserContext context)
    {
        try
        {
            var cookies = await context.CookiesAsync("https://api.sporteurope.tv");
            if (!cookies.Any(c => c.Name == "cs")) return false;
            var response = await context.APIRequest.GetAsync($"{BrowserProfile.Api}/web/personal/user", new APIRequestContextOptions
            {
                Headers = new Dictionary<string, string>
                {
                    ["accept"] = "application/json",
                    ["referer"] = BrowserProfile.Site + "/",
                    ["origin"] = BrowserProfile.Site,
                },
            });
            return response.Status == 200;
        }
        catch (PlaywrightException)
        {
            return false; // window is closing or the network hiccuped; the next round tries again
        }
    }
}
