using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SporteuropeTV.Cli;
using SporteuropeTV.Cli.Update;

namespace Setv.Tests;

public class SemVerTests
{
    private static SemVer V(string text) => SemVer.TryParse(text, out var version) ? version : throw new FormatException(text);

    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("v1.0.0-beta1.4", "1.0.0-beta1.4")]
    [InlineData("1.0.0-beta1.4+45e5e27d09", "1.0.0-beta1.4")]
    [InlineData(" 1.0.0 \n", "1.0.0")]
    public void Versions_and_tags_are_read(string text, string expected) => Assert.Equal(expected, V(text).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("1.0")]
    [InlineData("latest")]
    [InlineData("1.0.0-")]
    public void Other_text_is_no_version(string text) => Assert.False(SemVer.TryParse(text, out _));

    [Theory]
    [InlineData("1.0.0-beta1.9", "1.0.0-beta1.10")] // numbers by value, not as text
    [InlineData("1.0.0-beta1.10", "1.0.0")]         // a prerelease comes before its release
    [InlineData("1.0.0-beta1.2", "1.0.0-beta2.1")]
    [InlineData("1.0.0-beta1", "1.0.0-beta1.1")]
    [InlineData("1.0.0", "1.0.1-beta1.1")]
    [InlineData("0.9.9", "1.0.0-beta1.1")]
    [InlineData("1.9.0", "1.10.0")]
    public void Versions_are_ordered_by_the_rules_of_semver(string lower, string higher)
    {
        Assert.True(V(lower).CompareTo(V(higher)) < 0);
        Assert.True(V(higher).CompareTo(V(lower)) > 0);
    }

    [Fact]
    public void The_commit_id_does_not_make_a_different_version() =>
        Assert.Equal(V("1.0.0-beta1.4+aaaa"), V("1.0.0-beta1.4+bbbb"));
}

public class SelfUpdaterTests
{
    private const string Downloads = AppInfo.RepositoryUrl + "/releases/download/";

    private static SemVer V(string text) => SemVer.TryParse(text, out var version) ? version : throw new FormatException(text);

    private static Release R(string version, params ReleaseAsset[] assets) => new(V(version), "v" + version, "https://example.test/" + version, assets);

    private static readonly Release[] Published = [R("0.9.0"), R("1.0.0-beta1.2"), R("1.0.0-beta1.10"), R("1.0.0"), R("1.1.0-beta1.1")];

    [Fact]
    public void Newest_release_leaves_prereleases_out_unless_asked() =>
        Assert.Equal("1.0.0", SelfUpdater.Pick(Published, includePrereleases: false)!.Version.ToString());

    [Fact]
    public void Newest_release_with_prereleases_is_the_highest_version() =>
        Assert.Equal("1.1.0-beta1.1", SelfUpdater.Pick(Published, includePrereleases: true)!.Version.ToString());

    [Fact]
    public void A_wanted_version_is_taken_even_if_it_is_old_or_a_prerelease() =>
        Assert.Equal("1.0.0-beta1.2", SelfUpdater.Pick(Published, includePrereleases: false, V("1.0.0-beta1.2"))!.Version.ToString());

    [Fact]
    public void Nothing_is_picked_when_there_is_nothing_suitable()
    {
        Assert.Null(SelfUpdater.Pick([R("1.0.0-beta1.2")], includePrereleases: false));
        Assert.Null(SelfUpdater.Pick(Published, includePrereleases: true, V("2.0.0")));
        Assert.Null(SelfUpdater.Pick([], includePrereleases: true));
    }

    [Fact]
    public void Releases_are_read_from_githubs_answer_without_drafts_and_odd_tags()
    {
        var answer = JsonNode.Parse("""
            [
              { "tag_name": "v1.0.0-beta1.2", "draft": false, "prerelease": true, "html_url": "https://example.test/r",
                "assets": [ { "name": "setv-linux-x64", "browser_download_url": "https://example.test/a", "size": 5 }, { "name": "broken" } ] },
              { "tag_name": "v1.0.0", "draft": true, "assets": [] },
              { "tag_name": "nightly", "draft": false, "assets": [] }
            ]
            """);

        var release = Assert.Single(SelfUpdater.ParseReleases(answer));

        Assert.Equal("1.0.0-beta1.2", release.Version.ToString());
        Assert.Equal("https://example.test/r", release.PageUrl);
        Assert.Equal(new ReleaseAsset("setv-linux-x64", "https://example.test/a", 5), Assert.Single(release.Assets));
    }

    [Fact]
    public void Each_supported_machine_has_its_release_file()
    {
        Assert.Equal("setv-win-x64.exe", SelfUpdater.AssetName(OSPlatform.Windows, Architecture.X64));
        Assert.Equal("setv-linux-x64", SelfUpdater.AssetName(OSPlatform.Linux, Architecture.X64));
        Assert.Equal("setv-linux-arm64", SelfUpdater.AssetName(OSPlatform.Linux, Architecture.Arm64));
        Assert.Null(SelfUpdater.AssetName(OSPlatform.OSX, Architecture.Arm64));
        Assert.Null(SelfUpdater.AssetName(OSPlatform.Windows, Architecture.Arm64));
    }

    [Fact]
    public void Checksum_file_is_read_in_both_forms_sha256sum_writes()
    {
        var sums = SelfUpdater.ParseChecksums("ABC123  setv-linux-x64\r\ndef456 *setv-win-x64.exe\n\n");

        Assert.Equal("abc123", sums["setv-linux-x64"]);
        Assert.Equal("def456", sums["setv-win-x64.exe"]);
    }

    [Fact]
    public async Task A_download_that_matches_its_checksum_is_kept()
    {
        var content = Encoding.UTF8.GetBytes("the executable");
        using var folder = new TempFolder();
        using var updater = new SelfUpdater(new FakeDownloads(content, Sha256(content)));

        await updater.DownloadVerifiedAsync(ReleaseWithFiles(), "setv-linux-x64", folder.File("setv.new"));

        Assert.Equal(content, File.ReadAllBytes(folder.File("setv.new")));
    }

    [Fact]
    public async Task A_download_that_does_not_match_its_checksum_is_thrown_away()
    {
        using var folder = new TempFolder();
        using var updater = new SelfUpdater(new FakeDownloads(Encoding.UTF8.GetBytes("tampered"), Sha256(Encoding.UTF8.GetBytes("the executable"))));

        var error = await Assert.ThrowsAsync<SetvException>(() => updater.DownloadVerifiedAsync(ReleaseWithFiles(), "setv-linux-x64", folder.File("setv.new")));

        Assert.Contains("checksum", error.Message);
        Assert.False(File.Exists(folder.File("setv.new")));
    }

    [Fact]
    public async Task Without_a_checksum_file_nothing_is_downloaded()
    {
        using var folder = new TempFolder();
        var downloads = new FakeDownloads([1, 2, 3], "00");
        using var updater = new SelfUpdater(downloads);
        var release = R("1.0.0", new ReleaseAsset("setv-linux-x64", Downloads + "v1.0.0/setv-linux-x64", 3));

        await Assert.ThrowsAsync<SetvException>(() => updater.DownloadVerifiedAsync(release, "setv-linux-x64", folder.File("setv.new")));

        Assert.Empty(downloads.Requested);
    }

    [Fact]
    public async Task A_download_link_outside_the_repository_is_refused()
    {
        using var folder = new TempFolder();
        var downloads = new FakeDownloads([1, 2, 3], "00");
        using var updater = new SelfUpdater(downloads);
        var release = R("1.0.0",
            new ReleaseAsset("setv-linux-x64", "https://example.test/setv-linux-x64", 3),
            new ReleaseAsset(SelfUpdater.ChecksumFile, "https://example.test/SHA256SUMS", 3));

        await Assert.ThrowsAsync<SetvException>(() => updater.DownloadVerifiedAsync(release, "setv-linux-x64", folder.File("setv.new")));

        Assert.Empty(downloads.Requested);
    }

    [Fact]
    public void Replacing_puts_the_new_file_under_the_old_name()
    {
        using var folder = new TempFolder();
        var target = folder.File("setv.exe");
        File.WriteAllText(target, "old");
        File.WriteAllText(SelfUpdater.NewPath(target), "new");

        SelfUpdater.Replace(target, SelfUpdater.NewPath(target));

        Assert.Equal("new", File.ReadAllText(target));
        Assert.False(File.Exists(SelfUpdater.NewPath(target)));
        // Windows cannot overwrite a running program, so there the old file is kept aside until the next start.
        Assert.Equal(OperatingSystem.IsWindows(), File.Exists(SelfUpdater.OldPath(target)));
    }

    [Fact]
    public void Temporary_files_sit_next_to_the_executable_and_keep_its_extension()
    {
        var target = Path.Combine(Path.GetTempPath(), "bin", "setv.exe");

        Assert.Equal(Path.Combine(Path.GetTempPath(), "bin", "setv.new.exe"), SelfUpdater.NewPath(target));
        Assert.Equal(Path.Combine(Path.GetTempPath(), "bin", "setv.old.exe"), SelfUpdater.OldPath(target));
    }

    private static Release ReleaseWithFiles() => R("1.0.0",
        new ReleaseAsset("setv-linux-x64", Downloads + "v1.0.0/setv-linux-x64", 14),
        new ReleaseAsset(SelfUpdater.ChecksumFile, Downloads + "v1.0.0/SHA256SUMS", 80));

    private static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>Stands in for GitHub's downloads: one executable and the checksum file that claims a hash for it.</summary>
    private sealed class FakeDownloads(byte[] executable, string claimedHash) : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            Requested.Add(url);
            HttpContent content = url.EndsWith("/SHA256SUMS", StringComparison.Ordinal)
                ? new StringContent($"{claimedHash}  setv-linux-x64\n")
                : new ByteArrayContent(executable);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class TempFolder : IDisposable
    {
        private readonly string _path = Directory.CreateTempSubdirectory("setv-test-").FullName;

        public string File(string name) => Path.Combine(_path, name);

        public void Dispose() => Directory.Delete(_path, recursive: true);
    }
}
