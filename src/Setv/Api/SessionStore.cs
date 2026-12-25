using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SporteuropeTV.Cli.Api;

/// <summary>
/// Keeps the session cookies between runs. The file is equivalent to account access: on Windows it is
/// encrypted for the current user (DPAPI), elsewhere it is readable by the owner only.
/// </summary>
internal sealed class SessionStore(string path)
{
    private const int Version = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static SessionStore Default => new(AppPaths.SessionFile);

    private sealed record StoredCookie(string Name, string Value, string Domain, string Path, DateTime? Expires, bool Secure, bool HttpOnly);

    private sealed record Envelope(int Version, string Protection, string Payload);

    /// <summary>The stored cookies; empty when there is no file or it cannot be read (then a new sign-in is needed anyway).</summary>
    public CookieContainer Load()
    {
        var cookies = new CookieContainer();
        if (!File.Exists(path)) return cookies;
        try
        {
            var envelope = JsonSerializer.Deserialize<Envelope>(File.ReadAllText(path), Json)
                ?? throw new JsonException("empty file");
            var payload = Convert.FromBase64String(envelope.Payload);
            if (envelope.Protection == "dpapi")
            {
                if (!OperatingSystem.IsWindows()) throw new CryptographicException("the file was written on Windows");
                payload = ProtectedData.Unprotect(payload, null, DataProtectionScope.CurrentUser);
            }
            foreach (var c in JsonSerializer.Deserialize<List<StoredCookie>>(payload, Json) ?? [])
            {
                var cookie = new Cookie(c.Name, c.Value, c.Path, c.Domain) { Secure = c.Secure, HttpOnly = c.HttpOnly };
                if (c.Expires is { } expires) cookie.Expires = expires;
                cookies.Add(cookie);
            }
        }
        catch (Exception e) when (e is JsonException or FormatException or CryptographicException or CookieException)
        {
            Console.Error.WriteLine($"Warning: the stored session in {path} cannot be read ({e.Message}). A new sign-in is needed.");
            return new CookieContainer();
        }
        return cookies;
    }

    public void Save(CookieContainer cookies)
    {
        var stored = cookies.GetAllCookies()
            .Where(c => !c.Expired)
            .Select(c => new StoredCookie(c.Name, c.Value, c.Domain, c.Path,
                c.Expires == DateTime.MinValue ? null : c.Expires.ToUniversalTime(), c.Secure, c.HttpOnly))
            .ToList();
        var payload = JsonSerializer.SerializeToUtf8Bytes(stored, Json);
        var protection = "none";
        if (OperatingSystem.IsWindows())
        {
            payload = ProtectedData.Protect(payload, null, DataProtectionScope.CurrentUser);
            protection = "dpapi";
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new Envelope(Version, protection, Convert.ToBase64String(payload)), Json), new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temp, path, overwrite: true);
    }

    public void Delete()
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
