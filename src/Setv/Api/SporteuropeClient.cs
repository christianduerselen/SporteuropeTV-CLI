using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SporteuropeTV.Cli.Api;

/// <summary>A device (signed-in session) of the account, as the platform lists it.</summary>
internal sealed record Device(string Name, string? City, string? Country, DateTimeOffset? Created, DateTimeOffset? LastUsed, bool IsCurrent, string? DeleteUrl)
{
    public static List<Device> Parse(JsonNode? answer) =>
        answer.At("active_devices").Items().Select(d => new Device(
            d.Str("device_name") ?? "?", d.Str("city"), d.Str("country"),
            Time(d, "created_timestamp"), Time(d, "last_used_timestamp"),
            d.Flag("current_session"), d.Str("delete_url"))).ToList();

    public string Describe() =>
        $"{Name} ({string.Join(", ", new[] { City, Country }.Where(p => !string.IsNullOrEmpty(p)))}), last used {(LastUsed is { } t ? TimeFormat.ToLocalDisplay(t) : "-")}";

    private static DateTimeOffset? Time(JsonNode? device, string key) =>
        device.Long(key) is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
}

/// <summary>
/// Talks to the internal web API of sporteurope.tv (api.sporteurope.tv/api/...) the way the website does:
/// a cookie session, plus a CSRF token for writing calls. The session is kept in
/// the <see cref="SessionStore"/>; when it has expired and sign-in data is available, the client signs in
/// again by itself.
/// </summary>
internal sealed class SporteuropeClient : IDisposable
{
    public const string Site = "https://sporteurope.tv";
    public const string Api = "https://api.sporteurope.tv/api";
    private static readonly Uri ApiUri = new(Api + "/");

    private readonly HttpClient _http;
    private readonly CookieContainer _cookies;
    private readonly SessionStore _store;
    private readonly ICredentialProvider _credentials;
    private readonly DeviceLimitPolicy _deviceLimitPolicy;
    private bool _signedInThisRun;
    private bool _signedOut;
    private string? _profileId;

    /// <param name="transport">Replaces the network in tests.</param>
    public SporteuropeClient(Settings settings, SessionStore store, ICredentialProvider credentials, HttpMessageHandler? transport = null)
    {
        Language = settings.Language;
        _deviceLimitPolicy = settings.DeviceLimitPolicy;
        _store = store;
        _credentials = credentials;
        _cookies = store.Load();
        transport ??= new SocketsHttpHandler { UseCookies = false, AutomaticDecompression = DecompressionMethods.All };
        _http = new HttpClient(new CookieHandler(_cookies, transport));
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    /// <summary>Content language: sent as "lang" with every call and used for new posts.</summary>
    public string Language { get; }

    /// <summary>Whether session cookies are present. They may still turn out to be expired.</summary>
    public bool HasSession => _cookies.GetCookies(ApiUri).Any(c => c.Name == "cs");

    /// <summary>Calls the API and returns the parsed answer (null when the answer is not JSON).</summary>
    /// <param name="path">Path below /api, or an absolute URL.</param>
    public async Task<JsonNode?> CallAsync(string method, string path, JsonNode? body = null, IReadOnlyDictionary<string, object>? query = null)
    {
        if (!HasSession && !await TrySignInAsync())
            throw new SetvException("Not signed in. Run \"setv login\", or provide SETV_EMAIL and SETV_PASSWORD.", ExitCodes.NotSignedIn);

        var url = BuildUrl(path, query);
        var httpMethod = new HttpMethod(method);
        var write = httpMethod != HttpMethod.Get;
        var json = body?.ToJsonString();

        var response = await SendAsync(httpMethod, url, json, write);
        if (response.StatusCode == HttpStatusCode.Unauthorized && await TrySignInAsync())
        {
            response.Dispose();
            response = await SendAsync(httpMethod, url, json, write);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new SetvException("Session expired (401). Run \"setv login\", or provide SETV_EMAIL and SETV_PASSWORD.", ExitCodes.NotSignedIn);
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw new SetvException($"Error {(int)response.StatusCode} on {method} {url}\n{Truncate(text, 1500)}");
            return TryParse(text);
        }
    }

    /// <summary>
    /// Signs in with e-mail and password. At the device limit the platform answers with the list of
    /// devices; depending on the policy the least recently used ones are signed out to make room.
    /// </summary>
    public async Task SignInAsync(Credentials credentials, DeviceLimitPolicy? onDeviceLimit = null)
    {
        var policy = onDeviceLimit ?? _deviceLimitPolicy;
        var body = new JsonObject { ["email"] = credentials.Email, ["password"] = credentials.Password }.ToJsonString();

        for (var attempt = 1; ; attempt++)
        {
            (await SendAsync(HttpMethod.Get, new Uri(ApiUri, "web/personal/csrf"), null, xsrf: false)).Dispose();
            using var response = await SendAsync(HttpMethod.Post, new Uri(ApiUri, "web/auth/login"), body, xsrf: false);
            var text = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode)
            {
                _signedInThisRun = true;
                _signedOut = false;
                _profileId = null;
                _store.Save(_cookies);
                return;
            }

            var answer = TryParse(text);
            var status = (int)response.StatusCode;
            if (response.StatusCode == HttpStatusCode.Conflict && answer.At("active_devices") is not null)
            {
                var devices = Device.Parse(answer);
                if (policy == DeviceLimitPolicy.ReplaceOldest && attempt == 1)
                {
                    var count = Math.Max(1, answer.Int("need_to_remove") ?? 1);
                    foreach (var device in devices.OrderBy(d => d.LastUsed ?? DateTimeOffset.MinValue).Take(count))
                    {
                        await RemoveDeviceAsync(device);
                        Console.Error.WriteLine($"Device limit reached: signed out {device.Describe()}.");
                    }
                    continue;
                }
                throw new SetvException(
                    $"Sign-in refused: the device limit of the account ({answer.Str("device_limit") ?? "?"}) is reached.\n" +
                    string.Join("\n", devices.Select(d => "  " + d.Describe())) +
                    "\nRemove a device on sporteurope.tv, or let the tool sign out the least recently used one: setv login --replace-oldest-device",
                    ExitCodes.DeviceLimit);
            }

            // The answer is not shown raw: a validation error may echo what was sent.
            throw new SetvException($"Sign-in was rejected ({status}): {RejectionReason(answer)}", ExitCodes.NotSignedIn);
        }
    }

    /// <summary>Ends the session on the platform, which frees its device slot, and forgets it locally.</summary>
    public async Task SignOutAsync()
    {
        if (HasSession)
        {
            using var response = await SendAsync(HttpMethod.Post, new Uri(ApiUri, "web/personal/auth/logout"), null, xsrf: true);
            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Unauthorized)
                throw new SetvException($"Sign-out failed ({(int)response.StatusCode}). The local session was kept.");
        }
        _signedOut = true;
        _store.Delete();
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

    /// <summary>Devices of the account with the limit, as the platform reports them.</summary>
    public Task<JsonNode?> DevicesAsync() => CallAsync("GET", "web/personal/devices");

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

        // Quoted name and file name, as browsers send them; .NET's default form omits the quotes.
        var file = new ByteArrayContent(await File.ReadAllBytesAsync(path));
        file.Headers.ContentType = new MediaTypeHeaderValue(ImageMimeType(path));
        file.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
        {
            Name = "\"file\"",
            FileName = "\"" + Path.GetFileName(path).Replace("\"", "") + "\"",
        };
        using var form = new MultipartFormDataContent { file };
        using var request = new HttpRequestMessage(HttpMethod.Post, uploadUrl) { Content = form };
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("X-Accept-Language", Language);
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            throw new SetvException($"Image upload failed ({(int)response.StatusCode}): {Truncate(await response.Content.ReadAsStringAsync(), 500)}");
        return imageId;
    }

    /// <summary>Stores the session, whose cookies the platform renews while it is used.</summary>
    public void Dispose()
    {
        try
        {
            if (!_signedOut && HasSession) _store.Save(_cookies);
        }
        finally
        {
            _http.Dispose();
        }
    }

    internal static string ImageMimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        _ => "image/jpeg",
    };

    private static string UserAgent
    {
        get
        {
            var version = typeof(SporteuropeClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";
            return $"setv/{version} (+https://github.com/christianduerselen/SporteuropeTV-CLI)";
        }
    }

    /// <summary>Signs in with the configured sign-in data, at most once per run. False when there is none.</summary>
    private async Task<bool> TrySignInAsync()
    {
        if (_signedInThisRun) return false;
        if (_credentials.Resolve() is not { } credentials) return false;
        var renewing = HasSession;
        await SignInAsync(credentials);
        Console.Error.WriteLine(renewing ? "Session had expired: signed in again." : "Signed in.");
        return true;
    }

    private async Task RemoveDeviceAsync(Device device)
    {
        // The link comes from an API answer; only follow it back to the API itself.
        if (!Uri.TryCreate(device.DeleteUrl, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.Host != ApiUri.Host)
            throw new SetvException($"The platform gave no usable link to sign out {device.Name}.", ExitCodes.DeviceLimit);
        using var response = await SendAsync(HttpMethod.Delete, url, null, xsrf: false);
        if (!response.IsSuccessStatusCode)
            throw new SetvException($"Signing out {device.Name} failed ({(int)response.StatusCode}).", ExitCodes.DeviceLimit);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri url, string? json, bool xsrf)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        request.Headers.TryAddWithoutValidation("Referer", Site + "/");
        request.Headers.TryAddWithoutValidation("Origin", Site);
        if (xsrf) request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", await XsrfTokenAsync());
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return await _http.SendAsync(request);
    }

    /// <summary>Writing needs the CSRF token of the session, which the API hands out as a cookie.</summary>
    private async Task<string> XsrfTokenAsync()
    {
        (await SendAsync(HttpMethod.Get, new Uri(ApiUri, "web/personal/csrf"), null, xsrf: false)).Dispose();
        var token = _cookies.GetCookies(ApiUri).FirstOrDefault(c => c.Name == "XSRF-TOKEN")?.Value;
        if (string.IsNullOrEmpty(token))
            throw new SetvException("No CSRF cookie received. Please sign in again: setv login", ExitCodes.NotSignedIn);
        return Uri.UnescapeDataString(token);
    }

    private Uri BuildUrl(string path, IReadOnlyDictionary<string, object>? query)
    {
        var url = path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? path : $"{Api}/{path.TrimStart('/')}";
        var parameters = new Dictionary<string, object> { ["lang"] = Language };
        if (query is not null)
            foreach (var (key, value) in query) parameters[key] = value;
        var queryString = string.Join("&", parameters.Select(p =>
            $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(Convert.ToString(p.Value, System.Globalization.CultureInfo.InvariantCulture) ?? "")}"));
        return new Uri(url + (url.Contains('?') ? "&" : "?") + queryString);
    }

    /// <summary>
    /// The platform's reason for refusing a sign-in. Seen on the real site:
    /// {"errors":{"email":{"errors":["auth.invalid_credentials"]}}}.
    /// </summary>
    internal static string RejectionReason(JsonNode? answer)
    {
        var codes = (answer.At("errors") as JsonObject)?
            .SelectMany(field => (field.Value.At("errors") ?? field.Value).Items())
            .Select(code => code is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null)
            .Where(code => code is not null)
            .Distinct()
            .ToList() ?? [];
        if (codes.Contains("auth.invalid_credentials")) return "e-mail address or password not accepted (auth.invalid_credentials)";
        if (codes.Count > 0) return string.Join(", ", codes);
        return answer.Str("message") ?? "no reason given";
    }

    private static JsonNode? TryParse(string text)
    {
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return null; }
    }

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length];

    /// <summary>
    /// Applies the cookie jar to every request. Done here instead of in the socket handler so that the
    /// same code runs against the stand-in network of the tests.
    /// </summary>
    private sealed class CookieHandler(CookieContainer cookies, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var header = cookies.GetCookieHeader(uri);
            if (header.Length > 0) request.Headers.TryAddWithoutValidation("Cookie", header);

            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var value in values)
                {
                    try { cookies.SetCookies(uri, value); }
                    catch (CookieException) { /* a cookie this client cannot store is not one it needs */ }
                }
            }
            return response;
        }
    }
}
