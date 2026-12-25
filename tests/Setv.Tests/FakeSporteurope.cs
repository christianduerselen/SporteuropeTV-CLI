using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using SporteuropeTV.Cli.Api;

namespace Setv.Tests;

/// <summary>
/// Stands in for api.sporteurope.tv: cookie session, CSRF cookie, sign-in with device limit, as observed
/// on the real site.
/// </summary>
internal sealed class FakeSporteurope : HttpMessageHandler
{
    public const string Email = "creator@example.org";
    public const string Password = "correct horse battery staple";

    public sealed record FakeDevice(string Id, string Name, long LastUsed, string? DeleteUrl = null);

    /// <summary>Value of the "cs" cookie the server accepts; null when nobody is signed in.</summary>
    public string? ValidSession { get; set; }

    public int DeviceLimit { get; set; } = 2;
    public List<FakeDevice> Devices { get; } = [];
    public List<string> Calls { get; } = [];
    public int SignInAttempts => Calls.Count(c => c == "POST /api/web/auth/login");
    public string? LastXsrfHeader { get; private set; }
    public string? LastWriteContentType { get; private set; }
    public string? LastUserAgent { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Calls.Add($"{request.Method} {(request.RequestUri.Host == "api.sporteurope.tv" ? "" : request.RequestUri.Host)}{path}");
        LastUserAgent = request.Headers.UserAgent.ToString();

        if (path == "/api/web/personal/csrf")
            return Answer(HttpStatusCode.OK, "{}", "XSRF-TOKEN=tok%3D%3D; Domain=.sporteurope.tv; Path=/; Secure");

        if (path == "/api/web/auth/login")
        {
            var sent = JsonNode.Parse(body!);
            if (sent.Str("email") != Email || sent.Str("password") != Password)
                return Answer(HttpStatusCode.Unauthorized, """{"errors":{"email":{"errors":["auth.invalid_credentials"]}}}"""); // as the real site answers
            if (Devices.Count >= DeviceLimit)
                return Answer(HttpStatusCode.Conflict, DeviceList("DEVICE_LIMIT_REACHED", Devices.Count - DeviceLimit + 1).ToJsonString());
            ValidSession = "session-" + SignInAttempts;
            Devices.Add(new FakeDevice(ValidSession, "setv", 9_000));
            return Answer(HttpStatusCode.Created, "{}", $"cs={ValidSession}; Domain=.sporteurope.tv; Path=/; Secure; HttpOnly; Max-Age=31536000");
        }

        if (path.StartsWith("/api/signed/devices/") && request.Method == HttpMethod.Delete)
        {
            Devices.RemoveAll(d => path.EndsWith("/" + d.Id));
            return Answer(HttpStatusCode.OK, "{}");
        }

        var session = request.Headers.TryGetValues("Cookie", out var cookies)
            ? string.Join("; ", cookies).Split("; ").FirstOrDefault(c => c.StartsWith("cs="))?[3..]
            : null;
        if (ValidSession is null || session != ValidSession)
            return Answer(HttpStatusCode.Unauthorized, """{"message":"Unauthenticated."}""");

        if (request.Method != HttpMethod.Get)
        {
            LastXsrfHeader = request.Headers.TryGetValues("X-XSRF-TOKEN", out var token) ? token.Single() : null;
            LastWriteContentType = request.Content?.Headers.ContentType?.MediaType;
        }
        return path switch
        {
            "/api/web/personal/user" => Answer(HttpStatusCode.OK, """{"user":{"name":"Test Creator","profile":{"id":"profile-1","name":"Test Channel","slug":"test"}}}"""),
            "/api/web/personal/devices" => Answer(HttpStatusCode.OK, DeviceList("LIST_DEVICES", 0).ToJsonString()),
            "/api/web/personal/auth/logout" => SignOut(),
            "/api/frontend/personal/assets/post-1" when request.Method == HttpMethod.Delete => Answer(HttpStatusCode.NoContent, ""),
            "/api/frontend/personal/assets" when request.Method == HttpMethod.Post => Answer(HttpStatusCode.Created, """{"data":{"id":"new-1","status":"DRAFT"}}"""),
            _ => Answer(HttpStatusCode.NotFound, """{"message":"Not found."}"""),
        };
    }

    private HttpResponseMessage SignOut()
    {
        Devices.RemoveAll(d => d.Id == ValidSession);
        ValidSession = null;
        return Answer(HttpStatusCode.NoContent, "");
    }

    private JsonObject DeviceList(string reason, int needToRemove) => new()
    {
        ["active_devices"] = new JsonArray(Devices.Select(d => (JsonNode)new JsonObject
        {
            ["delete_url"] = d.DeleteUrl ?? $"https://api.sporteurope.tv/api/signed/devices/sig/{d.Id}",
            ["created_timestamp"] = d.LastUsed - 1,
            ["last_used_timestamp"] = d.LastUsed,
            ["current_session"] = d.Id == ValidSession,
            ["country"] = "DE",
            ["city"] = "Jena",
            ["device_name"] = d.Name,
        }).ToArray()),
        ["device_limit"] = DeviceLimit,
        ["need_to_remove"] = needToRemove,
        ["reason"] = reason,
    };

    private static HttpResponseMessage Answer(HttpStatusCode status, string json, params string[] setCookies)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        foreach (var cookie in setCookies) response.Headers.TryAddWithoutValidation("Set-Cookie", cookie);
        return response;
    }
}
