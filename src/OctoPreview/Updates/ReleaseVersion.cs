using System;
using System.Globalization;
using System.Linq;

namespace OctoPreview.Updates;

/// <summary>
/// A version as a release is named: SemVer 2 - "1.0.0-beta" - which is what the
/// installer (Velopack) wants, and what a GitHub release is tagged with
/// ("v1.0.0-beta" is read the same).
///
/// The scheme. A public release goes by the project's version alone, moved by
/// hand when a release is made: "1.0.0-beta", then "1.0.1-beta" - one update for
/// the public, however many builds were made in between. A build handed out of
/// the working repository is the last released version with its build number as
/// the last part of the label: "1.0.0-beta" and BUILD 167 give "1.0.0-beta.167".
/// By SemVer's rules that sorts above the release it was built on and below the
/// next one, so a tester's build is offered the next public version and never
/// the one it already has in it. The plain "1.1.0", when the beta is over, sorts
/// above every beta of the same numbers.
///
/// Compared by SemVer's rules; build metadata after '+' is read past.
/// </summary>
public sealed class ReleaseVersion : IComparable<ReleaseVersion>, IEquatable<ReleaseVersion>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }

    /// <summary>The pre-release label split at the dots - ["beta", "136"] - or empty for a release.</summary>
    public string[] Label { get; }

    public bool IsPrerelease => Label.Length > 0;

    private ReleaseVersion(int major, int minor, int patch, string[] label)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Label = label;
    }

    /// <summary>
    /// The build number of a working build - the last part of the label when it
    /// is a number ("167") - or null for a public release, which has none.
    /// </summary>
    public int? Build =>
        Label.Length > 0 && int.TryParse(Label[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>
    /// What the player is shown: the version, whole - "1.0.1-beta" for a release,
    /// "1.0.0-beta.167" for a working build. The same in either language.
    /// </summary>
    public string Shown => ToString();

    public override string ToString() =>
        $"{Major}.{Minor}.{Patch}" + (Label.Length > 0 ? "-" + string.Join(".", Label) : "");

    /// <summary>"1.0.0-beta", "v1.0.0-beta", "1.0.0-beta.167", "1.1.0"; null for anything that is not a version.</summary>
    public static ReleaseVersion? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim();
        if (s[0] is 'v' or 'V') s = s[1..];

        var plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];

        var dash = s.IndexOf('-');
        var core = dash < 0 ? s : s[..dash];
        var label = dash < 0 ? Array.Empty<string>() : s[(dash + 1)..].Split('.');

        var parts = core.Split('.');
        if (parts.Length != 3) return null;
        if (!Number(parts[0], out var major) || !Number(parts[1], out var minor) || !Number(parts[2], out var patch)) return null;
        if (dash >= 0 && (label.Length == 0 || label.Any(p => p.Length == 0 || !p.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))))
            return null;

        return new ReleaseVersion(major, minor, patch, label);
    }

    /// <summary>
    /// A working build's version from what the assembly calls itself -
    /// "1.0.0-beta build 167" - by the scheme above: "1.0.0-beta.167". Null when
    /// it cannot be read, and then nothing is compared and no update is offered.
    /// </summary>
    public static ReleaseVersion? OfBuild(string stamped)
    {
        var at = stamped.LastIndexOf(" build ", StringComparison.Ordinal);
        if (at < 0) return Parse(stamped);

        var version = Parse(stamped[..at]);
        var build = stamped[(at + 7)..].Trim();
        if (version is null || !Number(build, out _)) return version;

        return version.IsPrerelease
            ? new ReleaseVersion(version.Major, version.Minor, version.Patch, version.Label.Append(build).ToArray())
            : version;
    }

    /// <summary>
    /// A public release's version from the same words: the version alone,
    /// "1.0.0-beta" - what the installer was packed as, so the program and the
    /// installer agree on what is installed.
    /// </summary>
    public static ReleaseVersion? OfRelease(string stamped)
    {
        var at = stamped.LastIndexOf(" build ", StringComparison.Ordinal);
        return Parse(at < 0 ? stamped : stamped[..at]);
    }

    /// <summary>The version of the copy that is running: a release's, or a working build's.</summary>
    public static ReleaseVersion? Current => Branding.IsRelease ? OfRelease(Branding.Version) : OfBuild(Branding.Version);

    private static bool Number(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && (text.Length == 1 || text[0] != '0');

    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null) return 1;
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;

        // A release is newer than any pre-release of the same numbers.
        if (Label.Length == 0) return other.Label.Length == 0 ? 0 : 1;
        if (other.Label.Length == 0) return -1;

        for (var i = 0; i < Math.Min(Label.Length, other.Label.Length); i++)
        {
            var a = Label[i];
            var b = other.Label[i];
            var aNumber = int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var an);
            var bNumber = int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var bn);

            c = (aNumber, bNumber) switch
            {
                (true, true) => an.CompareTo(bn),
                (true, false) => -1,     // numbers come before words
                (false, true) => 1,
                _ => string.CompareOrdinal(a, b),
            };
            if (c != 0) return c;
        }

        return Label.Length.CompareTo(other.Label.Length);
    }

    /// <summary>True when <paramref name="candidate"/> is a newer release than <paramref name="current"/>.</summary>
    public static bool IsNewer(ReleaseVersion candidate, ReleaseVersion current) => candidate.CompareTo(current) > 0;

    public bool Equals(ReleaseVersion? other) => other is not null && CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is ReleaseVersion other && Equals(other);
    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);
}
