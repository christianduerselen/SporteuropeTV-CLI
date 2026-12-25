using System.CommandLine;
using System.Text.Json.Nodes;
using SporteuropeTV.Cli.Api;
using SporteuropeTV.Cli.Update;

namespace SporteuropeTV.Cli.Commands;

/// <summary>Replaces the running release executable with another release from GitHub.</summary>
internal static class SelfUpdateCommand
{
    public static Command Create()
    {
        var check = new Option<bool>("--check") { Description = "Only say whether there is a newer release. Nothing is downloaded." };
        var pre = new Option<bool>("--pre") { Description = "Also take prereleases (betas). This is the default when the running version is a prerelease itself." };
        var to = new Option<string?>("--to") { Description = "Move to exactly this version, e.g. 1.0.0. Older versions are allowed.", HelpName = "version" };
        var json = new Option<bool>("--json") { Description = "Print the result as JSON: current, release, update_available, updated, version (the one in place afterwards), install, release_url, note." };

        var command = new Command("self-update", "Replace this executable with the newest release from GitHub.") { check, pre, to, json };
        command.SetAction(async (parse, _) =>
        {
            try
            {
                await RunAsync(parse.GetValue(check), parse.GetValue(pre), parse.GetValue(to), parse.GetValue(json));
                return ExitCodes.Ok;
            }
            catch (TaskCanceledException)
            {
                throw new SetvException("GitHub did not answer in time. Nothing was changed.");
            }
        });
        return command;
    }

    private static async Task RunAsync(bool checkOnly, bool includePrereleases, string? wantedText, bool asJson)
    {
        if (!SemVer.TryParse(AppInfo.Version, out var current))
            throw new SetvException($"This build has no usable version ({AppInfo.Version}), so it cannot be compared with the releases.");
        SemVer? wanted = null;
        if (wantedText is not null)
            wanted = SemVer.TryParse(wantedText, out var parsed) ? parsed : throw new SetvException($"\"{wantedText}\" is not a version. Expected e.g. 1.0.0 or 1.0.0-beta1.2.");

        using var updater = new SelfUpdater();
        var releases = await updater.ReleasesAsync();
        includePrereleases |= current.IsPrerelease;
        var release = SelfUpdater.Pick(releases, includePrereleases, wanted);
        var install = SelfUpdater.DetectInstall();

        if (release is null)
        {
            var reason = wanted is { } missing
                ? $"There is no release {missing}. Available: {string.Join(", ", releases.Select(r => r.Version).OrderDescending())}."
                : includePrereleases || releases.Count == 0
                    ? "No release has been published yet."
                    : "Only prereleases have been published so far. Take them with --pre.";
            if (wanted is not null) throw new SetvException(reason);
            Report(asJson, current, null, install, updated: false, reason);
            return;
        }

        var order = release.Version.CompareTo(current);
        if (order == 0)
        {
            Report(asJson, current, release, install, updated: false, $"setv {current} is up to date.");
            return;
        }
        if (order < 0 && wanted is null)
        {
            Report(asJson, current, release, install, updated: false, $"setv {current} is newer than the newest release ({release.Version}).");
            return;
        }
        if (checkOnly)
        {
            Report(asJson, current, release, install, updated: false, $"setv {release.Version} is available (this is {current}): {release.PageUrl}");
            return;
        }

        var target = RequireReplaceable(install, release);
        var assetName = SelfUpdater.AssetNameForThisMachine()
            ?? throw new SetvException("The releases have no executable for this operating system and processor.");
        var download = SelfUpdater.NewPath(target);
        string done;
        try
        {
            Console.Error.WriteLine($"Downloading {assetName} of release {release.Tag} ...");
            await updater.DownloadVerifiedAsync(release, assetName, download);
            SelfUpdater.MakeExecutable(download, like: target);

            // The checksum says the file is the one of the release; this says it also runs on this machine.
            var reported = SelfUpdater.ReportedVersion(download);
            if (!SemVer.TryParse(reported, out var reportedVersion) || reportedVersion != release.Version)
                throw new SetvException($"The downloaded {assetName} does not run here or is not version {release.Version} (it reported: {reported ?? "nothing"}). Nothing was changed.");

            // A release executable loads parts of itself from its own file when it first needs them. After
            // the swap that file is another program, so everything still to be said is put together now
            // (seen for real: composing the JSON afterwards crashed), and only written out afterwards.
            done = Compose(asJson, current, release, install, updated: true, $"Updated setv {current} -> {release.Version} ({target}).");
            Console.Out.Flush();
            SelfUpdater.Replace(target, download);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SelfUpdater.TryDelete(download);
            throw new SetvException($"Cannot replace {target}: {e.Message} Nothing was changed.");
        }
        catch
        {
            SelfUpdater.TryDelete(download);
            throw;
        }
        Console.Out.WriteLine(done);
    }

    /// <summary>The file to replace, or an explanation of who updates this installation instead.</summary>
    private static string RequireReplaceable(InstallKind install, Release release)
    {
        switch (install)
        {
            case InstallKind.DotnetTool:
                var package = $"{AppInfo.PackageId}.{release.Version}.nupkg";
                var source = release.Asset(package) is null
                    ? $"Build the package of {release.Tag} from source (see the README)"
                    : $"Download {package} from {release.PageUrl} into a folder";
                throw new SetvException(
                    $"This setv was installed as a .NET tool, so dotnet has to update it; self-update would leave dotnet with wrong records.\n" +
                    $"{source} and run:\n  dotnet tool update --global {AppInfo.PackageId} --add-source <folder> --version {release.Version}");
            case InstallKind.Other:
                throw new SetvException(
                    "This setv is not a release executable (it runs on an installed .NET runtime, e.g. a build from source), so self-update leaves it alone. " +
                    $"Release {release.Tag}: {release.PageUrl}");
            default:
                return Environment.ProcessPath ?? throw new SetvException("Cannot tell where the running executable is.");
        }
    }

    private static void Report(bool asJson, SemVer current, Release? release, InstallKind install, bool updated, string message) =>
        Console.WriteLine(Compose(asJson, current, release, install, updated, message));

    private static string Compose(bool asJson, SemVer current, Release? release, InstallKind install, bool updated, string message)
    {
        if (!asJson) return message;
        var result = new JsonObject
        {
            ["command"] = "self-update",
            ["current"] = current.ToString(),
            ["release"] = release?.Version.ToString(),
            ["update_available"] = release is not null && release.Version.CompareTo(current) > 0,
            ["updated"] = updated,
            ["version"] = (updated ? release!.Version : current).ToString(),
            ["install"] = install switch { InstallKind.Executable => "executable", InstallKind.DotnetTool => "dotnet-tool", _ => "other" },
            ["release_url"] = release?.PageUrl,
            ["note"] = message,
        };
        return result.ToPrettyJson();
    }
}
