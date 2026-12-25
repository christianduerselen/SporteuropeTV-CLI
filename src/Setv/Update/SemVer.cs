using System.Globalization;
using System.Text.RegularExpressions;

namespace SporteuropeTV.Cli.Update;

/// <summary>
/// A SemVer 2 version, compared by the rules of the specification: 1.0.0-beta1.9 comes before
/// 1.0.0-beta1.10, and every prerelease before its release. Build metadata ("+commit") is ignored.
/// </summary>
internal readonly partial record struct SemVer(int Major, int Minor, int Patch, string Prerelease) : IComparable<SemVer>
{
    public bool IsPrerelease => Prerelease.Length > 0;

    [GeneratedRegex(@"^v?(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$")]
    private static partial Regex Pattern();

    /// <summary>Reads "1.2.3", "v1.2.3-beta1.4" or "1.2.3-beta1.4+commit".</summary>
    public static bool TryParse(string? text, out SemVer version)
    {
        version = default;
        var match = Pattern().Match(text?.Trim() ?? "");
        if (!match.Success
            || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            || !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
            return false;
        version = new SemVer(major, minor, patch, match.Groups[4].Value);
        return true;
    }

    public int CompareTo(SemVer other)
    {
        var order = Major.CompareTo(other.Major);
        if (order == 0) order = Minor.CompareTo(other.Minor);
        if (order == 0) order = Patch.CompareTo(other.Patch);
        if (order != 0 || Prerelease == other.Prerelease) return order;
        if (!IsPrerelease) return 1;
        if (!other.IsPrerelease) return -1;

        var mine = Prerelease.Split('.');
        var theirs = other.Prerelease.Split('.');
        for (var i = 0; i < Math.Min(mine.Length, theirs.Length); i++)
        {
            var mineIsNumber = long.TryParse(mine[i], NumberStyles.None, CultureInfo.InvariantCulture, out var a);
            var theirsIsNumber = long.TryParse(theirs[i], NumberStyles.None, CultureInfo.InvariantCulture, out var b);
            order = (mineIsNumber, theirsIsNumber) switch
            {
                (true, true) => a.CompareTo(b),
                (true, false) => -1, // numbers come before words
                (false, true) => 1,
                _ => string.CompareOrdinal(mine[i], theirs[i]),
            };
            if (order != 0) return order;
        }
        return mine.Length.CompareTo(theirs.Length);
    }

    public override string ToString() => IsPrerelease ? $"{Major}.{Minor}.{Patch}-{Prerelease}" : $"{Major}.{Minor}.{Patch}";
}
