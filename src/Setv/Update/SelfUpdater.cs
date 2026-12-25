using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using SporteuropeTV.Cli.Api;

namespace SporteuropeTV.Cli.Update;

internal sealed record ReleaseAsset(string Name, string Url, long Size);

internal sealed record Release(SemVer Version, string Tag, string PageUrl, IReadOnlyList<ReleaseAsset> Assets)
{
    public ReleaseAsset? Asset(string name) => Assets.FirstOrDefault(a => a.Name == name);
}

/// <summary>How this copy of the tool got onto the machine, which decides who may replace it.</summary>
internal enum InstallKind
{
    /// <summary>A release executable: one file that contains everything. This is what self-update replaces.</summary>
    Executable,

    /// <summary>Installed with "dotnet tool install". dotnet keeps track of it, so dotnet has to update it.</summary>
    DotnetTool,

    /// <summary>Anything else that runs on an installed .NET runtime, e.g. a build from source.</summary>
    Other,
}

/// <summary>
/// Finds releases of the tool on GitHub, downloads the executable for this machine, verifies it and puts
/// it in place of the running one.
/// </summary>
internal sealed class SelfUpdater : IDisposable
{
    public const string ChecksumFile = "SHA256SUMS";

    private const string ReleasesUrl = "https://api.github.com/repos/" + AppInfo.Repository + "/releases?per_page=100";

    /// <summary>Downloads are only taken from the releases of this repository.</summary>
    private const string DownloadPrefix = AppInfo.RepositoryUrl + "/releases/download/";

    private readonly HttpClient _http;

    public SelfUpdater(HttpMessageHandler? transport = null)
    {
        _http = new HttpClient(transport ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromMinutes(10), // an executable is some 40 MB
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
    }

    public void Dispose() => _http.Dispose();

    /// <summary>The published releases, prereleases included, in no particular order.</summary>
    public async Task<IReadOnlyList<Release>> ReleasesAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesUrl);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await _http.SendAsync(request);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new SetvException("GitHub refused the request, probably because of its limit for anonymous calls. Try again later.");
        if (!response.IsSuccessStatusCode)
            throw new SetvException($"GitHub answered {(int)response.StatusCode} to the question for the releases.");
        return ParseReleases(JsonNode.Parse(await response.Content.ReadAsStringAsync()));
    }

    /// <summary>The releases in GitHub's answer whose tag is a version. Drafts are left out.</summary>
    internal static IReadOnlyList<Release> ParseReleases(JsonNode? answer)
    {
        var releases = new List<Release>();
        foreach (var item in answer.Items())
        {
            if (item.Flag("draft") || !SemVer.TryParse(item.Str("tag_name"), out var version)) continue;
            var assets = item.At("assets").Items()
                .Where(a => a.Str("name") is not null && a.Str("browser_download_url") is not null)
                .Select(a => new ReleaseAsset(a.Str("name")!, a.Str("browser_download_url")!, a.Long("size") ?? 0))
                .ToList();
            releases.Add(new Release(version, item.Str("tag_name")!, item.Str("html_url") ?? AppInfo.RepositoryUrl + "/releases", assets));
        }
        return releases;
    }

    /// <summary>
    /// The release to move to: exactly <paramref name="wanted"/> when given, else the highest version,
    /// counting prereleases only when asked to. Null when there is none.
    /// </summary>
    internal static Release? Pick(IEnumerable<Release> releases, bool includePrereleases, SemVer? wanted = null) =>
        wanted is { } version
            ? releases.FirstOrDefault(r => r.Version == version)
            : releases.Where(r => includePrereleases || !r.Version.IsPrerelease).MaxBy(r => r.Version);

    /// <summary>Name of the release file for an operating system and processor, or null when none is published for it.</summary>
    internal static string? AssetName(OSPlatform system, Architecture processor) => (system, processor) switch
    {
        _ when system == OSPlatform.Windows && processor == Architecture.X64 => "setv-win-x64.exe",
        _ when system == OSPlatform.Linux && processor == Architecture.X64 => "setv-linux-x64",
        _ when system == OSPlatform.Linux && processor == Architecture.Arm64 => "setv-linux-arm64",
        _ => null,
    };

    public static string? AssetNameForThisMachine()
    {
        var system = OperatingSystem.IsWindows() ? OSPlatform.Windows : OperatingSystem.IsLinux() ? OSPlatform.Linux : OSPlatform.OSX;
        return AssetName(system, RuntimeInformation.ProcessArchitecture);
    }

    /// <summary>The lines "hash  name" of a sha256sum file as name -> lower-case hash.</summary>
    internal static Dictionary<string, string> ParseChecksums(string text)
    {
        var sums = new Dictionary<string, string>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 2) sums[parts[1].TrimStart('*')] = parts[0].ToLowerInvariant();
        }
        return sums;
    }

    /// <summary>
    /// Downloads <paramref name="assetName"/> of the release to <paramref name="file"/> and compares it with
    /// the release's checksum file. A file that does not match is deleted again.
    /// </summary>
    public async Task DownloadVerifiedAsync(Release release, string assetName, string file)
    {
        var asset = release.Asset(assetName)
            ?? throw new SetvException($"Release {release.Tag} has no file {assetName}.");
        var checksums = release.Asset(ChecksumFile)
            ?? throw new SetvException($"Release {release.Tag} has no {ChecksumFile}, so a download could not be verified. Nothing was changed.");
        var expected = ParseChecksums(await _http.GetStringAsync(CheckedUrl(checksums.Url))).GetValueOrDefault(assetName)
            ?? throw new SetvException($"{ChecksumFile} of release {release.Tag} does not list {assetName}. Nothing was changed.");

        try
        {
            using (var response = await _http.GetAsync(CheckedUrl(asset.Url), HttpCompletionOption.ResponseHeadersRead))
            {
                if (!response.IsSuccessStatusCode)
                    throw new SetvException($"GitHub answered {(int)response.StatusCode} to the download of {assetName}.");
                await using var target = File.Create(file);
                await response.Content.CopyToAsync(target);
            }
            string actual;
            await using (var written = File.OpenRead(file))
                actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(written));
            if (actual != expected)
                throw new SetvException($"The downloaded {assetName} does not match its checksum in {ChecksumFile}. Nothing was changed.");
        }
        catch
        {
            TryDelete(file);
            throw;
        }
    }

    /// <summary>What kind of installation the running program is.</summary>
    public static InstallKind DetectInstall()
    {
        // A release executable carries its assemblies inside itself. Every other kind has setv.dll next to it.
        var directory = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(directory, "setv.dll"))) return InstallKind.Executable;
        var separator = Path.DirectorySeparatorChar;
        return directory.Contains($"{separator}.store{separator}", StringComparison.Ordinal) ? InstallKind.DotnetTool : InstallKind.Other;
    }

    /// <summary>Where the download is kept until it replaces <paramref name="target"/>: next to it, so the swap is a rename.</summary>
    public static string NewPath(string target) => Sibling(target, "new");

    /// <summary>Where Windows keeps the replaced executable until the next start, see <see cref="Replace"/>.</summary>
    public static string OldPath(string target) => Sibling(target, "old");

    private static string Sibling(string target, string mark) =>
        Path.Combine(Path.GetDirectoryName(target)!, $"{Path.GetFileNameWithoutExtension(target)}.{mark}{Path.GetExtension(target)}");

    /// <summary>Gives <paramref name="file"/> the permissions of <paramref name="like"/>, and in any case the one to run it.</summary>
    public static void MakeExecutable(string file, string like)
    {
        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(file, File.GetUnixFileMode(like) | UnixFileMode.UserExecute);
    }

    /// <summary>The version that the program in <paramref name="file"/> reports about itself, or null when it does not run.</summary>
    public static string? ReportedVersion(string file)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, "--version")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            return output.GetAwaiter().GetResult().Trim();
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Puts <paramref name="replacement"/> in place of <paramref name="target"/>. Elsewhere that is one
    /// rename. Windows does not let a running program be overwritten, but lets it be renamed: the old
    /// file is moved aside and removed at the next start (<see cref="RemoveLeftover"/>).
    /// </summary>
    public static void Replace(string target, string replacement)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.Move(replacement, target, overwrite: true);
            return;
        }
        var old = OldPath(target);
        File.Move(target, old, overwrite: true);
        try
        {
            File.Move(replacement, target);
        }
        catch
        {
            File.Move(old, target); // without this the command would be gone
            throw;
        }
    }

    /// <summary>Removes what an earlier update left next to the running program. Called at every start; costs one file check.</summary>
    public static void RemoveLeftover()
    {
        if (Environment.ProcessPath is not { } path) return;
        var old = OldPath(path);
        if (File.Exists(old)) TryDelete(old);
    }

    public static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Still in use, e.g. by another running setv. The next start tries again.
        }
    }

    private static string CheckedUrl(string url) =>
        url.StartsWith(DownloadPrefix, StringComparison.Ordinal)
            ? url
            : throw new SetvException($"The release points to a download outside {DownloadPrefix}. Nothing was downloaded.");
}
