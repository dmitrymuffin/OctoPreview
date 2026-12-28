using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Media;
using OctoPreview.Input;
using OctoPreview.Localization;

namespace OctoPreview.Import;

/// <summary>One pilot's preview from another tool: where it sat, and how wide when that tool said.</summary>
public sealed record ImportedPreview(string Pilot, double Left, double Top, double? Width);

/// <summary>One rotation from another tool: its pilots in order, and its keys in this tool's words.</summary>
public sealed record ImportedGroup(string Name, IReadOnlyList<string> Members, string? Next, string? Previous);

/// <summary>What a settings file of EVE-O Preview or EVE-X Preview holds, in this tool's terms.</summary>
public sealed class ImportPlan
{
    public required string Source { get; init; }

    /// <summary>The profile of the other tool that was read, when it has profiles (EVE-X does).</summary>
    public string Profile { get; init; } = "";

    /// <summary>Its other profiles, for saying that only one was taken.</summary>
    public IReadOnlyList<string> OtherProfiles { get; init; } = Array.Empty<string>();

    public List<ImportedPreview> Previews { get; } = new();
    public List<ImportedGroup> Groups { get; } = new();

    /// <summary>The previews' width there, as the size most of them had.</summary>
    public double? Width { get; set; }

    /// <summary>0..1.</summary>
    public double? Opacity { get; set; }

    /// <summary>The frame of the client in front.</summary>
    public Color? Active { get; set; }

    /// <summary>What was there and is not carried over, each with what to do instead.</summary>
    public List<string> NotCarried { get; } = new();
}

/// <summary>
/// Reads the settings of the two previews almost everybody arrives from - EVE-O
/// Preview and EVE-X Preview - into one plan of what to carry over: where each
/// pilot's preview sat, how big and how solid the previews were, the colour of
/// the active frame, and the rotations with their keys.
///
/// Both write JSON; that is where the likeness ends. EVE-O keys everything by
/// window title ("EVE - Name"), writes positions as "x, y" strings and its keys
/// in Windows Forms words ("Control+F14"); EVE-X keys by pilot name, keeps a
/// set of profiles, and writes AutoHotkey ("^XButton1"). The examples both
/// ship with - "Example DPS Toon 1", "Example Name1" - are not pilots and are
/// left out.
///
/// Read only: nothing in the other tool's file is changed.
/// </summary>
public static class ForeignConfig
{
    public static ImportPlan Read(string path, string? profile = null)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });
        var root = doc.RootElement;

        if (root.TryGetProperty("_Profiles", out _)) return EveX(root, profile);
        if (root.TryGetProperty("FlatLayout", out _) || root.TryGetProperty("CycleGroup1ClientsOrder", out _)) return EveO(root);

        throw new FormatException(L.T("ImportNotKnown"));
    }

    // ---- EVE-O Preview --------------------------------------------------------------------

    private static ImportPlan EveO(JsonElement root)
    {
        var plan = new ImportPlan { Source = "EVE-O Preview" };

        var perClient = Bool(root, "EnablePerClientThumbnailLayouts");
        if (perClient) plan.NotCarried.Add(L.T("ImportEveOPerClient"));

        if (root.TryGetProperty("FlatLayout", out var flat) && flat.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in flat.EnumerateObject())
            {
                var pilot = Pilot(entry.Name);
                if (pilot is null || Pair(entry.Value.GetString()) is not { } at) continue;

                var width = root.TryGetProperty("PerClientThumbnailSize", out var sizes) && sizes.TryGetProperty(entry.Name, out var own)
                    ? Pair(own.GetString())?.A
                    : null;
                plan.Previews.Add(new ImportedPreview(pilot, at.A, at.B, width));
            }
        }

        if (root.TryGetProperty("ThumbnailSize", out var size) && Pair(size.GetString()) is { } wh) plan.Width = wh.A;
        if (root.TryGetProperty("ThumbnailsOpacity", out var opacity) && opacity.TryGetDouble(out var o)) plan.Opacity = Math.Clamp(o, 0, 1);
        if (Bool(root, "EnableActiveClientHighlight") && root.TryGetProperty("ActiveClientHighlightColor", out var colour))
            plan.Active = Colour(colour.GetString());

        for (var n = 1; n <= 5; n++)
        {
            if (!root.TryGetProperty($"CycleGroup{n}ClientsOrder", out var order) || order.ValueKind != JsonValueKind.Object) continue;

            var members = order.EnumerateObject()
                .Select(e => (Pilot: Pilot(e.Name), Rank: e.Value.TryGetInt32(out var r) ? r : int.MaxValue))
                .Where(m => m.Pilot is not null)
                .OrderBy(m => m.Rank)
                .Select(m => m.Pilot!)
                .ToList();
            if (members.Count == 0) continue;

            plan.Groups.Add(new ImportedGroup($"Cycle {n}", members,
                FirstKey(root, $"CycleGroup{n}ForwardHotkeys", EveOKey),
                FirstKey(root, $"CycleGroup{n}BackwardHotkeys", EveOKey)));
        }

        if (root.TryGetProperty("ClientHotkey", out var own2) && own2.ValueKind == JsonValueKind.Object && own2.EnumerateObject().Any())
            plan.NotCarried.Add(L.T("ImportOwnHotkeys"));
        if (root.TryGetProperty("ClientLayout", out var clients) && clients.ValueKind == JsonValueKind.Object && clients.EnumerateObject().Any())
            plan.NotCarried.Add(L.T("ImportClientWindows"));
        if (Bool(root, "MinimizeInactiveClients")) plan.NotCarried.Add(L.T("ImportMinimise"));

        return plan;
    }

    /// <summary>"Control+F14", in Windows Forms words, as a gesture of this tool; null for anything it cannot be.</summary>
    internal static string? EveOKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var gesture = Gesture.Parse(text.Replace("Control", "Ctrl", StringComparison.OrdinalIgnoreCase));
        return gesture.IsEmpty ? null : gesture.ToString();
    }

    // ---- EVE-X Preview --------------------------------------------------------------------

    private static ImportPlan EveX(JsonElement root, string? wanted)
    {
        var profiles = root.GetProperty("_Profiles").EnumerateObject().Select(p => p.Name).ToList();
        var last = root.TryGetProperty("global_Settings", out var global) && global.TryGetProperty("LastUsedProfile", out var lu)
            ? lu.GetString() ?? ""
            : "";

        var name = wanted is not null && profiles.Contains(wanted) ? wanted
                 : profiles.Contains(last) ? last
                 : profiles.FirstOrDefault(p => p != "Default") ?? profiles.FirstOrDefault() ?? "";
        if (name.Length == 0) throw new FormatException(L.T("ImportNotKnown"));

        var profile = root.GetProperty("_Profiles").GetProperty(name);
        var plan = new ImportPlan
        {
            Source = "EVE-X Preview",
            Profile = name,
            OtherProfiles = profiles.Where(p => p != name).ToList(),
        };

        var widths = new List<double>();
        if (profile.TryGetProperty("Thumbnail Positions", out var places) && places.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in places.EnumerateObject())
            {
                var pilot = Pilot(entry.Name);
                if (pilot is null) continue;
                var x = Number(entry.Value, "x");
                var y = Number(entry.Value, "y");
                if (x is null || y is null) continue;

                var width = Number(entry.Value, "width");
                if (width is { } w) widths.Add(w);
                plan.Previews.Add(new ImportedPreview(pilot, x.Value, y.Value, width));
            }
        }

        // The size most of them had is the size; the rest keep their own.
        plan.Width = widths.Count > 0
            ? widths.GroupBy(w => w).OrderByDescending(g => g.Count()).First().Key
            : global.ValueKind == JsonValueKind.Object && global.TryGetProperty("ThumbnailStartLocation", out var start) ? Number(start, "width") : null;

        if (profile.TryGetProperty("Thumbnail Settings", out var look))
        {
            if (Number(look, "ThumbnailOpacity") is { } percent) plan.Opacity = Math.Clamp(percent / 100.0, 0, 1);
            if (Number(look, "ShowClientHighlightBorder") is not 0 && look.TryGetProperty("ClientHighligtColor", out var colour))
                plan.Active = Colour(colour.GetString());
        }

        if (profile.TryGetProperty("Hotkey Groups", out var groups) && groups.ValueKind == JsonValueKind.Object)
        {
            foreach (var group in groups.EnumerateObject())
            {
                var members = group.Value.TryGetProperty("Characters", out var chars) && chars.ValueKind == JsonValueKind.Array
                    ? chars.EnumerateArray().Select(c => Pilot(c.GetString() ?? "")).Where(p => p is not null).Select(p => p!).Distinct().ToList()
                    : new List<string>();
                if (members.Count == 0) continue;

                var next = AhkKey(Text(group.Value, "ForwardsHotkey"), plan);
                var previous = AhkKey(Text(group.Value, "BackwardsHotkey"), plan);
                plan.Groups.Add(new ImportedGroup(group.Name, members, next, previous));
            }
        }

        if (profile.TryGetProperty("Hotkeys", out var own) && own.ValueKind == JsonValueKind.Array &&
            own.EnumerateArray().Any(h => h.ValueKind == JsonValueKind.Object && h.EnumerateObject().Any(p => Pilot(p.Name) is not null)))
            plan.NotCarried.Add(L.T("ImportOwnHotkeys"));
        if (profile.TryGetProperty("Client Possitions", out var clients) && clients.ValueKind == JsonValueKind.Object && clients.EnumerateObject().Any())
            plan.NotCarried.Add(L.T("ImportClientWindows"));
        if (profile.TryGetProperty("Client Settings", out var settings) && Number(settings, "MinimizeInactiveClients") is 1)
            plan.NotCarried.Add(L.T("ImportMinimise"));

        return plan;
    }

    /// <summary>
    /// An AutoHotkey key - "XButton1", "^F2", "+!Tab" - as a gesture of this
    /// tool. "a &amp; b", AutoHotkey's two-key chords, have no equivalent here and
    /// are named in what was not carried.
    /// </summary>
    internal static string? AhkKey(string? text, ImportPlan? plan = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var key = text.Trim();

        if (key.Contains('&'))
        {
            plan?.NotCarried.Add(L.T("ImportChord", key));
            return null;
        }

        var modifiers = new List<string>();
        while (key.Length > 1)
        {
            var mod = key[0] switch { '^' => "Ctrl", '!' => "Alt", '+' => "Shift", '#' => "Win", '~' or '*' or '$' => "", _ => null };
            if (mod is null) break;
            if (mod.Length > 0) modifiers.Add(mod);
            key = key[1..];
        }

        var name = key.ToLowerInvariant() switch
        {
            "xbutton1" => "Mouse4",
            "xbutton2" => "Mouse5",
            "mbutton"  => "Mouse3",
            "lbutton"  => "Mouse1",
            "rbutton"  => "Mouse2",
            var k when k.Length == 1 && char.IsDigit(k[0]) => "D" + k,
            _ => key,
        };

        var gesture = Gesture.Parse(string.Join("+", modifiers.Append(name)));
        return gesture.IsEmpty ? null : gesture.ToString();
    }

    // ---- shared ---------------------------------------------------------------------------

    /// <summary>A pilot's name out of a window title or a name, or null for the examples the tools ship with.</summary>
    internal static string? Pilot(string text)
    {
        var name = text.StartsWith("EVE - ", StringComparison.Ordinal) ? text[6..] : text;
        name = name.Trim();
        if (name.Length == 0 || name == "EVE") return null;
        if (name.StartsWith("Example ", StringComparison.OrdinalIgnoreCase)) return null;
        if (name.StartsWith("cycle group", StringComparison.OrdinalIgnoreCase)) return null;
        return name;
    }

    private static string? FirstKey(JsonElement root, string property, Func<string?, string?> read) =>
        root.TryGetProperty(property, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(k => read(k.GetString())).FirstOrDefault(k => k is not null)
            : null;

    private static (double A, double B)? Pair(string? text)
    {
        var parts = (text ?? "").Split(',', StringSplitOptions.TrimEntries);
        return parts.Length == 2
               && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
               && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
               && double.IsFinite(a) && double.IsFinite(b)      // "NaN" parses, and settings holding it cannot be saved
            ? (a, b)
            : null;
    }

    /// <summary>"128, 128, 255", "#E36A0D" or "Red".</summary>
    private static Color? Colour(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length == 3 && parts.All(p => byte.TryParse(p, out _)))
            return Color.FromRgb(byte.Parse(parts[0]), byte.Parse(parts[1]), byte.Parse(parts[2]));

        return Config.ColourText.Parse(text.StartsWith('#') || !char.IsLetter(text[0]) ? (text.StartsWith('#') ? text : "#" + text) : text);
    }

    private static bool Bool(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>A number, whether written as one or as a string of one - EVE-X writes both.</summary>
    private static double? Number(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number) return value.GetDouble();
        return value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
               && double.IsFinite(n) ? n : null;
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
