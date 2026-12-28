using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OctoPreview.Config;

/// <summary>
/// What changed between two versions of the settings, as lines a person can
/// read: "Preview.Opacity: 200 -> 180", "Alerts[3].Look.Fill: true -> false".
///
/// Every save goes through here and into the dev log, so "it was fine and
/// then it was not" can be answered with what was changed, and when - by a
/// click on a tab, by a drag, by a profile switch - without asking anybody
/// what they touched.
///
/// Anything whose name says it is a secret - a key, a token, a webhook, a
/// password - is written as changed, never as its value.
/// </summary>
public static class ConfigDiff
{
    private static readonly Regex Secret = new("(key|token|webhook|password|secret)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The changes, at most <paramref name="limit"/> of them, and how many there were in all.</summary>
    public static (IReadOnlyList<string> Lines, int Total) Between(string? before, string after, int limit = 40)
    {
        var old = Flatten(before);
        var now = Flatten(after);

        var lines = new List<string>();
        var total = 0;

        foreach (var path in old.Keys.Union(now.Keys).OrderBy(p => p, StringComparer.Ordinal))
        {
            old.TryGetValue(path, out var a);
            now.TryGetValue(path, out var b);
            if (a == b) continue;

            total++;
            if (lines.Count >= limit) continue;

            var hidden = Secret.IsMatch(Last(path));
            lines.Add(hidden
                ? $"{path}: (secret, changed)"
                : $"{path}: {a ?? "(none)"} -> {b ?? "(none)"}");
        }

        return (lines, total);
    }

    private static string Last(string path)
    {
        var dot = path.LastIndexOf('.');
        return dot < 0 ? path : path[(dot + 1)..];
    }

    private static Dictionary<string, string> Flatten(string? json)
    {
        var flat = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json)) return flat;

        try
        {
            using var doc = JsonDocument.Parse(json);
            Walk(doc.RootElement, "", flat);
        }
        catch (JsonException caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // A version that does not parse has no fields to compare.
        }

        return flat;
    }

    private static void Walk(JsonElement element, string path, Dictionary<string, string> flat)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                    Walk(property.Value, path.Length == 0 ? property.Name : path + "." + property.Name, flat);
                break;

            case JsonValueKind.Array:
                var i = 0;
                foreach (var item in element.EnumerateArray()) Walk(item, $"{path}[{i++}]", flat);
                if (i == 0) flat[path] = "[]";
                break;

            default:
                var text = element.ToString();
                flat[path] = text.Length <= 120 ? text : text[..120] + "...";
                break;
        }
    }
}
