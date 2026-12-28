using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// A build that does not know a field must not throw it away (16.11: build 116,
/// left running, saved the settings on its way out and took every account, the
/// accounts' previews, the notifications' look and more with it). Every class in
/// the settings keeps what it does not know and writes it back; and a build that
/// opens settings another build wrote keeps a copy of them first.
/// </summary>
public sealed class UnknownFieldsTests
{
    [Fact]
    public void EveryClassInTheSettingsKeepsWhatItDoesNotKnow()
    {
        var missing = SettingsTypes()
            .Where(t => !t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Any(p => p.GetCustomAttribute<JsonExtensionDataAttribute>() is not null))
            .Select(t => t.FullName)
            .OrderBy(n => n)
            .ToArray();

        Assert.True(missing.Length == 0, "Without [JsonExtensionData]: " + string.Join(", ", missing));
    }

    [Fact]
    public void AFieldFromANewerBuildSurvivesALoadAndASave()
    {
        using var dir = new TempFolder("octo-unknown");
        var path = dir.File("config.json");
        var config = AppConfig.Load(path);
        var group = config.AddCharacterGroup("Prime");
        config.Save();

        // A newer build wrote fields this one has never heard of, at the top and deep inside.
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        json["FromTheFuture"] = new JsonObject { ["Answer"] = 42 };
        json["Profiles"]![0]!["FutureProfileField"] = "kept";
        json["CharacterGroups"]![0]!["FutureGroupField"] = new JsonArray(1, 2, 3);
        File.WriteAllText(path, json.ToJsonString());

        config = AppConfig.Load(path);
        config.CharacterGroups.Single().Name = "Renamed";
        config.Save();

        var saved = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(42, (int)saved["FromTheFuture"]!["Answer"]!);
        Assert.Equal("kept", (string)saved["Profiles"]![0]!["FutureProfileField"]!);
        Assert.Equal(3, saved["CharacterGroups"]![0]!["FutureGroupField"]!.AsArray().Count);
        Assert.Equal("Renamed", (string)saved["CharacterGroups"]![0]!["Name"]!);
    }

    [Fact]
    public void SettingsAnotherBuildWroteAreCopiedAsideBeforeThisOneTouchesThem()
    {
        using var dir = new TempFolder("octo-build-copy");
        var path = dir.File("config.json");
        var config = AppConfig.Load(path);
        config.Save();
        Assert.Equal(Branding.Version, config.SavedBy);

        // Written by this build: nothing to copy.
        AppConfig.Load(path);
        Assert.Empty(Directory.GetFiles(dir.Path, "config.before-*.json"));

        // Written by another build (or by one from before the field existed): copied once.
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        json["SavedBy"] = "0.2.0-beta build 99999";
        File.WriteAllText(path, json.ToJsonString());
        AppConfig.Load(path);
        var copy = Assert.Single(Directory.GetFiles(dir.Path, "config.before-*.json"));
        Assert.Contains("99999", File.ReadAllText(copy));
    }

    [Fact]
    public void ASecondMeetingWithAnotherBuildsSettingsIsCopiedToo()
    {
        using var dir = new TempFolder("octo-build-copy-twice");
        var path = dir.File("config.json");
        AppConfig.Load(path).Save();

        void WrittenBy(string build, double scale)
        {
            var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            json["SavedBy"] = build;
            json["Scale"] = scale;
            File.WriteAllText(path, json.ToJsonString());
        }

        WrittenBy("0.2.0-beta build 99998", 1.25);
        AppConfig.Load(path);
        AppConfig.Load(path);                       // the same file again: no second copy of it
        Assert.Single(Directory.GetFiles(dir.Path, "config.before-*.json"));

        // The player goes to the other build and comes back: other settings, their own copy.
        WrittenBy("0.2.0-beta build 99999", 1.5);
        AppConfig.Load(path);
        var copies = Directory.GetFiles(dir.Path, "config.before-*.json");
        Assert.Equal(2, copies.Length);
        Assert.Contains(copies, c => File.ReadAllText(c).Contains("99998"));
        Assert.Contains(copies, c => File.ReadAllText(c).Contains("99999"));
    }

    /// <summary>Every class the settings are made of, from AppConfig down.</summary>
    private static IEnumerable<Type> SettingsTypes()
    {
        var seen = new HashSet<Type>();
        var queue = new Queue<Type>(new[] { typeof(AppConfig) });
        while (queue.Count > 0)
        {
            var type = queue.Dequeue();
            if (!seen.Add(type)) continue;
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetCustomAttribute<JsonIgnoreAttribute>() is not null) continue;
                if (property.GetCustomAttribute<JsonExtensionDataAttribute>() is not null) continue;
                if (property.GetIndexParameters().Length > 0) continue;
                if (property.SetMethod is not { IsPublic: true } && !IsCollection(property.PropertyType)) continue;
                foreach (var inner in Inside(property.PropertyType))
                    if (Ours(inner)) queue.Enqueue(inner);
            }
        }
        return seen;
    }

    private static bool IsCollection(Type type) => type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type);

    private static IEnumerable<Type> Inside(Type type)
    {
        var nullable = Nullable.GetUnderlyingType(type);
        if (nullable is not null) type = nullable;
        if (type.IsArray) return Inside(type.GetElementType()!);
        if (type.IsGenericType) return type.GetGenericArguments().SelectMany(Inside).Append(type);
        return new[] { type };
    }

    private static bool Ours(Type type) =>
        type.Namespace?.StartsWith("OctoPreview", StringComparison.Ordinal) == true && type.IsClass && !type.IsAbstract && !typeof(Delegate).IsAssignableFrom(type);
}
