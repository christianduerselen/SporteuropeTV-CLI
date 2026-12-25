using System.Reflection;

namespace SporteuropeTV.Cli;

/// <summary>What this build is and where it comes from.</summary>
internal static class AppInfo
{
    /// <summary>GitHub repository, "owner/name". Releases are looked up here.</summary>
    public const string Repository = "christianduerselen/SporteuropeTV-CLI";

    public const string RepositoryUrl = "https://github.com/" + Repository;

    /// <summary>Package id of the .NET tool.</summary>
    public const string PackageId = "SporteuropeTV.Cli";

    /// <summary>SemVer 2 version of this build without the commit id, e.g. "1.0.0-beta1.4".</summary>
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>Sent with every request, so that the tool is recognizable for what it is.</summary>
    public static string UserAgent => $"setv/{Version} (+{RepositoryUrl})";
}
