using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Import;

/// <summary>
/// Puts what was read from EVE-O or EVE-X into a profile of its own.
///
/// A new profile, never the one in force: the setup the player already has is
/// not touched, the imported one is a switch away, and if it is not wanted it
/// is deleted like any other. It starts as a copy of the current profile - the
/// colours and crops they already set stay - with the imported places, size,
/// opacity and active frame laid over, and the imported rotations as its
/// rotations.
/// </summary>
public static class ForeignImport
{
    public static Profile Apply(AppConfig config, ImportPlan plan, string profileName)
    {
        var profile = config.AddProfile(profileName);

        if (plan.Width is { } width) profile.Scale = PreviewSettings.ScaleForWidth(width);
        if (plan.Opacity is { } opacity) profile.Opacity = (byte)Math.Round(opacity * 255);
        if (plan.Active is { } active) profile.ActiveColour = ColourText.Describe(active);

        foreach (var preview in plan.Previews)
        {
            var place = profile.Placements.TryGetValue(preview.Pilot, out var had) ? had : new PreviewPlacement();
            place.Left = preview.Left;
            place.Top = preview.Top;
            place.Positioned = true;
            place.Visible = true;

            // A size of its own only when it had one there.
            place.Scale = preview.Width is { } own && plan.Width is { } common && Math.Abs(own - common) > 0.5
                ? PreviewSettings.ScaleForWidth(own)
                : null;

            profile.Placements[preview.Pilot] = place;
            if (!config.KnownCharacters.Contains(preview.Pilot, StringComparer.OrdinalIgnoreCase))
                config.KnownCharacters.Add(preview.Pilot);
        }

        // The rotations of the import are this profile's rotations; the hot
        // group, which every profile keeps, stays.
        profile.Groups.RemoveAll(id => config.CharacterGroups.Any(g => g.Id == id && !g.Hot));

        foreach (var imported in plan.Groups)
        {
            var group = config.AddGroupTo(profile, Unique(config, imported.Name, plan.Source));
            group.Members = imported.Members.ToList();
            group.Next = imported.Next;
            group.Previous = imported.Previous;

            foreach (var pilot in imported.Members)
                if (!config.KnownCharacters.Contains(pilot, StringComparer.OrdinalIgnoreCase))
                    config.KnownCharacters.Add(pilot);
        }

        return profile;
    }

    /// <summary>
    /// Reads the other tool's file. What went wrong is reported with its code
    /// and handed back in words; a file with no pilots and no groups counts as
    /// wrong too - there is nothing in it to bring.
    ///
    /// The words are for the player, whole and the same for every way a file
    /// can be wrong: it did not fit, and which file is wanted. What exactly the
    /// reader tripped on - the system's own message - goes to the logs with the
    /// code; under a button it was noise, and often not in the player's language.
    /// </summary>
    public static ImportPlan? TryRead(string file, out string? failure)
    {
        failure = null;
        Diagnostics.DevLog.Note("import", $"file {file}" + (System.IO.File.Exists(file) ? $", {new System.IO.FileInfo(file).Length} bytes" : ""));

        ImportPlan plan;
        try { plan = ForeignConfig.Read(file); }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException)
        {
            var problem = ex switch
            {
                FormatException => Diagnostics.Problems.ImportUnknown,
                System.IO.IOException or UnauthorizedAccessException => Diagnostics.Problems.ImportUnreadable,
                System.Text.Json.JsonException => Diagnostics.Problems.ImportBroken,
                _ => Diagnostics.Problems.ImportOdd,
            };
            failure = problem.ReportAndTell(L.T("ImportNotFit"), $"{System.IO.Path.GetFileName(file)}: {ex.Message}", ex);
            return null;
        }

        Note(plan);
        if (plan.Previews.Count == 0 && plan.Groups.Count == 0)
        {
            failure = Diagnostics.Problems.ImportEmpty.ReportAndTell(L.T("ImportEmpty"), $"{plan.Source}, {System.IO.Path.GetFileName(file)}");
            return null;
        }

        return plan;
    }

    /// <summary>Makes the profile of a plan that was read and agreed to. Saving and switching are the caller's.</summary>
    public static Profile Make(AppConfig config, ImportPlan plan)
    {
        var name = ProfileName(plan);
        var profile = Apply(config, plan, name);
        Diagnostics.DevLog.Note("import", $"made profile '{name}': {plan.Previews.Count} previews, {plan.Groups.Count} groups");
        return profile;
    }

    /// <summary>A group's name, with where it came from when this tool already has one by that name.</summary>
    private static string Unique(AppConfig config, string name, string source)
    {
        if (config.CharacterGroups.All(g => !g.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return name;

        var tagged = $"{name} ({source})";
        for (var n = 2; config.CharacterGroups.Any(g => g.Name.Equals(tagged, StringComparison.OrdinalIgnoreCase)); n++)
            tagged = $"{name} ({source} {n})";
        return tagged;
    }

    /// <summary>The name the new profile gets: where it came from, and which of its profiles.</summary>
    public static string ProfileName(ImportPlan plan) =>
        plan.Profile.Length > 0 ? $"{plan.Source}: {plan.Profile}" : plan.Source;

    /// <summary>What the import will do, in a few lines for the question before it.</summary>
    /// <summary>
    /// Everything the plan holds, into the dev log line by line: which tool, which
    /// profile, every pilot with their place, every group with its keys, and what
    /// was left behind. "The import got my groups wrong" is answered from this.
    /// </summary>
    public static void Note(ImportPlan plan)
    {
        static string Num(double? v) => v is { } x ? x.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "-";
        Diagnostics.DevLog.Note("import", $"read as {plan.Source}" + (plan.Profile.Length > 0 ? $", profile '{plan.Profile}'" : "") +
            (plan.OtherProfiles.Count > 0 ? $", left: {string.Join(", ", plan.OtherProfiles.Select(p => "'" + p + "'"))}" : "") +
            $"; width {Num(plan.Width)}, opacity {Num(plan.Opacity)}, frame {(plan.Active is { } c ? c.ToString() : "-")}");
        foreach (var preview in plan.Previews)
            Diagnostics.DevLog.Note("import", $"  pilot '{preview.Pilot}' at {Num(preview.Left)},{Num(preview.Top)} width {Num(preview.Width)}");
        foreach (var group in plan.Groups)
            Diagnostics.DevLog.Note("import", $"  group '{group.Name}': {string.Join(", ", group.Members)}; next {group.Next ?? "-"}, previous {group.Previous ?? "-"}");
        foreach (var left in plan.NotCarried.Distinct())
            Diagnostics.DevLog.Note("import", $"  not carried: {left}");
    }

    public static string Describe(ImportPlan plan)
    {
        var lines = new List<string> { L.T("ImportWillMake", ProfileName(plan)) };

        if (plan.Previews.Count > 0) lines.Add(L.T("ImportPreviews", plan.Previews.Count));
        if (plan.Width is { } width) lines.Add(L.T("ImportSize", width, PreviewSettings.ScaleForWidth(width)));
        if (plan.Opacity is { } opacity) lines.Add(L.T("ImportOpacity", Math.Round(opacity * 100)));
        if (plan.Active is { } active) lines.Add(L.T("ImportActive", ColourText.Describe(active)));

        foreach (var group in plan.Groups)
        {
            var keys = string.Join(" / ", new[] { group.Next, group.Previous }.Where(k => k is not null));
            lines.Add(L.T("ImportGroup", group.Name, group.Members.Count, keys.Length > 0 ? keys : L.T("ImportNoKeys")));
        }

        if (plan.OtherProfiles.Count > 0) lines.Add(L.T("ImportOtherProfiles", string.Join(", ", plan.OtherProfiles)));

        if (plan.NotCarried.Count > 0)
        {
            lines.Add("");
            lines.Add(L.T("ImportNotCarried"));
            lines.AddRange(plan.NotCarried.Distinct().Select(n => "  - " + n));
        }

        lines.Add("");
        lines.Add(L.T("ImportCurrentKept"));
        return string.Join("\n", lines);
    }
}
