using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OctoPreview.Config;

/// <summary>
/// Brings back what a build from before the signed settings threw away.
///
/// 29.11, 17:17-18:52: a September build (it still wrote the alerts' frame
/// switch, gone since 01.10) was started on the owner's machine and saved
/// the settings. It knew nothing of accounts, so the thirteen pilots placed
/// on accounts, both account names, every profile's account places, the
/// groups' looks, the active frame style and the developer key all went, and
/// the build that opened the file next had nothing to keep. Builds since
/// 16.11 keep what they do not know (#219), but a build from before that
/// cannot be taught anything now.
///
/// So every save also goes into config.signed.json, beside the settings.
/// The builds that drop fields are exactly the ones that do not sign the
/// file, so an unsigned config.json next to a signed copy means one of them
/// has been at it: every field the copy has and the file lacks is put back,
/// at any depth, profiles and groups matched by id. What the old build did
/// change - a group renamed, a preview moved - stays as it left it. The file
/// as the old build left it is kept as config.before-repair.json.
/// </summary>
public static class ConfigRepair
{
    /// <summary>The signed copy kept beside a settings file.</summary>
    public static string SignedCopyOf(string path) =>
        Path.Combine(Path.GetDirectoryName(path) ?? ".", Path.GetFileNameWithoutExtension(path) + ".signed.json");

    /// <summary>Where the file as the old build left it is kept, once repaired.</summary>
    public static string BeforeRepairOf(string path) =>
        Path.Combine(Path.GetDirectoryName(path) ?? ".", Path.GetFileNameWithoutExtension(path) + ".before-repair.json");

    /// <summary>
    /// The settings with what the old build dropped put back, and which fields
    /// those were; null when there is nothing to do - the file is signed, the
    /// copy is not, either does not read, or nothing is missing.
    /// </summary>
    public static (string Json, IReadOnlyList<string> Restored)? Repair(string fileJson, string signedJson)
    {
        JsonObject? file, signed;
        try
        {
            file = JsonNode.Parse(fileJson) as JsonObject;
            signed = JsonNode.Parse(signedJson) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
        if (file is null || signed is null) return null;
        if (IsSigned(file) || !IsSigned(signed)) return null;

        var restored = new List<string>();
        Merge(file, signed, "", restored);
        restored.Remove(nameof(AppConfig.SavedBy));
        if (restored.Count == 0) return null;

        // Signed by nobody still: the build that loads it signs it on its first save.
        file.Remove(nameof(AppConfig.SavedBy));
        return (file.ToJsonString(), restored);
    }

    private static bool IsSigned(JsonObject settings) =>
        settings[nameof(AppConfig.SavedBy)] is JsonValue by && by.TryGetValue<string>(out var text) && text.Length > 0;

    private static void Merge(JsonObject into, JsonObject from, string path, List<string> restored)
    {
        foreach (var (name, value) in from.ToList())
        {
            var at = path.Length == 0 ? name : path + "/" + name;
            if (!into.ContainsKey(name))
            {
                into[name] = value?.DeepClone();
                restored.Add(at);
                continue;
            }

            switch (into[name], value)
            {
                case (JsonObject inner, JsonObject source):
                    Merge(inner, source, at, restored);
                    break;
                case (JsonArray inner, JsonArray source):
                    MergeById(inner, source, at, restored);
                    break;
            }
        }
    }

    /// <summary>Profiles, groups and the like: the same one is the one with the same id, wherever it stands in the list.</summary>
    private static void MergeById(JsonArray into, JsonArray from, string path, List<string> restored)
    {
        var byId = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var item in into)
            if (item is JsonObject o && IdOf(o) is { } id) byId.TryAdd(id, o);

        foreach (var item in from)
            if (item is JsonObject source && IdOf(source) is { } id && byId.TryGetValue(id, out var target))
                Merge(target, source, $"{path}[{id}]", restored);
    }

    private static string? IdOf(JsonObject item) =>
        item["Id"] is JsonValue id && id.TryGetValue<string>(out var text) && text.Length > 0 ? text : null;
}
