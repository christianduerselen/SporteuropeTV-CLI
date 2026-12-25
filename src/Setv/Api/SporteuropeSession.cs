using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace SporteuropeTV.Cli.Api;

/// <summary>
/// Talks to the internal web API of sporteurope.tv (api.sporteurope.tv/api/...) with the session of the
/// tool's own browser profile. The password is never read or stored: signing in happens by hand in the
/// browser window ("setv login"), afterwards only the session cookies of that profile are used.
/// </summary>
internal sealed class SporteuropeSession : IAsyncDisposable
{
    private const string ApiOrigin = "https://api.sporteurope.tv";

    private readonly IPlaywright _playwright;
    private readonly IBrowserContext _context;
    private bool _sessionRenewed;
    private string? _profileId;

    private SporteuropeSession(IPlaywright playwright, IBrowserContext context, string language)
    {
        _playwright = playwright;
        _context = context;
        Language = language;
    }

    /// <summary>Content language: sent as "lang" with every call and used for new posts.</summary>
    public string Language { get; }

    public static async Task<SporteuropeSession> OpenAsync(Settings settings)
    {
        if (!Directory.Exists(AppPaths.Profile))
            throw new SetvException("No session found. Please sign in first: setv login", ExitCodes.NotSignedIn);

        var playwright = await Playwright.CreateAsync();
        try
        {
            var context = await BrowserProfile.LaunchAsync(playwright, settings, headless: true);
            return new SporteuropeSession(playwright, context, settings.Language);
        }
        catch (PlaywrightException e)
        {
            playwright.Dispose();
            throw new SetvException($"Cannot open the browser profile (is the login window still open?): {FirstLine(e.Message)}");
        }
    }

    /// <summary>Calls the API and returns the parsed answer (null when the answer is not JSON).</summary>
    /// <param name="path">Path below /api, or an absolute URL.</param>
    public async Task<JsonNode?> CallAsync(string method, string path, JsonNode? body = null, IReadOnlyDictionary<string, object>? query = null)
    {
        var url = path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? path : $"{BrowserProfile.Api}/{path.TrimStart('/')}";
        var parameters = new Dictionary<string, object> { ["lang"] = Language };
        if (query is not null)
            foreach (var (key, value) in query) parameters[key] = value;

        var response = await _context.APIRequest.FetchAsync(url, new APIRequestContextOptions
        {
            Method = method,
            Params = parameters,
            Headers = await HeadersAsync(write: method != "GET"),
            DataString = body?.ToJsonString(),
        });

        if (response.Status == 401 && !_sessionRenewed)
        {
            // The web app renews the session while the page loads; bare API calls do not.
            _sessionRenewed = true;
            await RenewSessionAsync();
            return await CallAsync(method, path, body, query);
        }
        if (response.Status == 401)
            throw new SetvException("Session expired (401). Please sign in again: setv login", ExitCodes.NotSignedIn);

        var text = await response.TextAsync();
        if (!response.Ok)
            throw new SetvException($"Error {response.Status} on {method} {url}\n{Truncate(text, 1500)}");

        try { return JsonNode.Parse(text); }
        catch (JsonException) { return null; }
    }

    /// <summary>Account of the session, including its creator profile.</summary>
    public async Task<JsonNode?> UserAsync() => (await CallAsync("GET", "web/personal/user")).Unwrap("user");

    /// <summary>Id of the creator profile (channel) the session belongs to.</summary>
    public async Task<string> ProfileIdAsync() =>
        _profileId ??= (await UserAsync()).At("profile").Str("id")
            ?? throw new SetvException("The signed-in account has no creator profile.");

    /// <summary>Stream inputs of the channel.</summary>
    public async Task<List<JsonNode?>> LivestreamsAsync() =>
        (await CallAsync("GET", "frontend/personal/livestreams")).Unwrap("data").Items().ToList();

    public async Task<JsonNode?> AssetAsync(string id) =>
        (await CallAsync("GET", $"frontend/personal/assets/{Uri.EscapeDataString(id)}")).Unwrap("data");

    /// <summary>Uploads a post image and returns the id to reference it by.</summary>
    public async Task<string> UploadImageAsync(string path)
    {
        var slot = await CallAsync("POST", "frontend/personal/media-files/images", new JsonObject
        {
            ["transformation_group"] = "asset_image",
            ["profile_id"] = await ProfileIdAsync(),
        });
        var uploadUrl = slot.Str("upload_url");
        var imageId = slot.Str("id");
        if (uploadUrl is null || imageId is null)
            throw new SetvException("The API did not return an upload location for the image.");

        var form = _context.APIRequest.CreateFormData();
        form.Set("file", new FilePayload
        {
            Name = Path.GetFileName(path),
            MimeType = ImageMimeType(path),
            Buffer = await File.ReadAllBytesAsync(path),
        });
        var response = await _context.APIRequest.PostAsync(uploadUrl, new APIRequestContextOptions
        {
            Headers = new Dictionary<string, string> { ["X-Accept-Language"] = Language, ["accept"] = "application/json" },
            Multipart = form,
        });
        if (!response.Ok)
            throw new SetvException($"Image upload failed ({response.Status}): {Truncate(await response.TextAsync(), 500)}");
        return imageId;
    }

    public async ValueTask DisposeAsync()
    {
        try { await _context.CloseAsync(); }
        catch (PlaywrightException) { }
        finally { _playwright.Dispose(); }
    }

    internal static string ImageMimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        _ => "image/jpeg",
    };

    private async Task<Dictionary<string, string>> HeadersAsync(bool write)
    {
        var headers = new Dictionary<string, string>
        {
            ["accept"] = "application/json, text/plain, */*",
            ["referer"] = BrowserProfile.Site + "/",
            ["origin"] = BrowserProfile.Site,
        };
        if (!write) return headers;

        // Writing needs the CSRF token of the session, which the API hands out as a cookie.
        await _context.APIRequest.GetAsync($"{BrowserProfile.Api}/web/personal/csrf", new APIRequestContextOptions { Headers = headers });
        var cookies = await _context.CookiesAsync(ApiOrigin);
        var token = cookies.FirstOrDefault(c => c.Name == "XSRF-TOKEN")?.Value;
        if (string.IsNullOrEmpty(token))
            throw new SetvException("No CSRF cookie received. Please sign in again: setv login", ExitCodes.NotSignedIn);

        headers["x-xsrf-token"] = Uri.UnescapeDataString(token);
        headers["content-type"] = "application/json";
        return headers;
    }

    private async Task RenewSessionAsync()
    {
        try
        {
            var page = await _context.NewPageAsync();
            await page.GotoAsync(BrowserProfile.Site + "/", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle, Timeout = 45_000 });
            await page.WaitForTimeoutAsync(2000);
            await page.CloseAsync();
        }
        catch (Exception e) when (e is PlaywrightException or TimeoutException)
        {
            // The repeated call reports the expired session.
        }
    }

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length];

    private static string FirstLine(string text) => Truncate(text.Split('\n')[0].Trim(), 200);
}
