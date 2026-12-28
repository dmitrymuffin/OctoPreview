using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using OctoPreview.Config;
using OctoPreview.Localization;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// Every setting into one file and back out on another computer (owner 29.11):
/// what goes, what stays behind, and that the old settings are kept aside.
/// </summary>
public sealed class SettingsMoveTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("octo-move-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private AppConfig Setup()
    {
        var config = new AppConfig();
        config.KnownCharacters.AddRange(new[] { "Fake Pilot 17", "Fake Pilot 24" });
        var group = config.AddCharacterGroup("Main");
        group.Members.AddRange(new[] { "Fake Pilot 17", "Fake Pilot 24" });
        config.ClientMemories.Add(new ClientMemory { ProcessId = 1234, Character = "Fake Pilot 17", StartedAt = DateTime.Now });
        config.SoftwareRender = true;
        config.GameLogDirectory = @"Z:\nowhere\EVE\logs";

        var sound = Path.Combine(_dir, "scram.wav");
        File.WriteAllBytes(sound, new byte[] { 1, 2, 3, 4 });
        config.Alerts.First().SoundFile = sound;
        return config;
    }

    [Fact]
    public void ARoundTripCarriesTheSetupAndLeavesTheMachineBehind()
    {
        var zip = Path.Combine(_dir, SettingsMove.SuggestedName(DateTime.Now));
        Assert.Equal(1, SettingsMove.Export(Setup(), zip));

        var package = SettingsMove.Read(zip);
        Assert.Equal(1, package.Groups);
        Assert.Equal(2, package.Pilots);
        Assert.Equal(1, package.Sounds);

        // the new computer already has settings of its own
        var target = Path.Combine(_dir, "new-pc", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "{ \"Language\": \"en\" }");

        var backup = SettingsMove.Apply(package, target);
        Assert.True(File.Exists(Path.Combine(_dir, "new-pc", backup)));
        Assert.StartsWith("config.before-import-", backup);

        var taken = JsonNode.Parse(File.ReadAllText(target))!.AsObject();
        Assert.False(taken.ContainsKey("ClientMemories"));
        Assert.False(taken.ContainsKey("SoftwareRender"));
        Assert.False(taken.ContainsKey("GameLogDirectory"));     // not on this computer
        Assert.True(taken["Welcomed"]!.GetValue<bool>());

        var config = AppConfig.FromJson(File.ReadAllText(target));
        Assert.Contains(config.CharacterGroups, g => g.Name == "Main" && g.Members.Count == 2);
        var sound = config.Alerts.First().SoundFile;
        Assert.Equal(Path.Combine(_dir, "new-pc", "sounds", "scram.wav"), sound);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(sound));
    }

    [Fact]
    public void TheComputerTakingAFileInKeepsWhatIsItsOwn()
    {
        var zip = Path.Combine(_dir, SettingsMove.SuggestedName(DateTime.Now));
        var from = Setup();
        from.SoftwareRender = false;
        SettingsMove.Export(from, zip);

        // this computer draws in software and remembers a client of its own
        var here = new AppConfig { SoftwareRender = true, BackdropAwake = 3.5 };
        here.ClientMemories.Add(new ClientMemory { ProcessId = 77, Character = "Fake Pilot 3", StartedAt = DateTime.Now });
        var target = Path.Combine(_dir, "this-pc", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, here.Snapshot());

        SettingsMove.Apply(SettingsMove.Read(zip), target);

        var taken = AppConfig.FromJson(File.ReadAllText(target));
        Assert.True(taken.SoftwareRender);
        Assert.Equal(3.5, taken.BackdropAwake);
        Assert.Equal("Fake Pilot 3", Assert.Single(taken.ClientMemories).Character);
        Assert.Equal(2, taken.KnownCharacters.Count);   // and the setup arrived all the same
    }

    [Fact]
    public void AnyOtherZipIsRefused()
    {
        var zip = Path.Combine(_dir, "OctoPreview-settings-other.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("readme.txt").Open())) writer.Write("hello");

        Assert.Throws<InvalidDataException>(() => SettingsMove.Read(zip));
        Assert.Null(SettingsMove.FindNearby(new[] { _dir }));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("7")]
    [InlineData("null")]
    [InlineData("{ \"Format\": 7 }")]
    [InlineData("{ \"Format\": [ \"octopreview-settings\" ] }")]
    public void AManifestThatIsNotOursIsRefusedLikeAnyOtherFile(string manifest)
    {
        // It came out as the unhandled-error box - at the first start too, where
        // such a file lying in Downloads is looked at before the welcome.
        var zip = Path.Combine(_dir, "OctoPreview-settings-odd.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("manifest.json").Open())) writer.Write(manifest);
            using (var writer = new StreamWriter(archive.CreateEntry("settings.json").Open())) writer.Write("{}");
        }

        Assert.Throws<InvalidDataException>(() => SettingsMove.Read(zip));
        Assert.Null(SettingsMove.FindNearby(new[] { _dir }));
    }

    [Fact]
    public void TheNewestFileLyingAboutIsFound()
    {
        var older = Path.Combine(_dir, "OctoPreview-settings-2026-11-01.zip");
        var newer = Path.Combine(_dir, "OctoPreview-settings-2026-11-29.zip");
        SettingsMove.Export(Setup(), older);
        File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddDays(-28));
        SettingsMove.Export(Setup(), newer);

        Assert.Equal(newer, SettingsMove.FindNearby(new[] { _dir, Path.Combine(_dir, "missing") })!.Path);
    }

    /// <summary>
    /// On a copy of real settings: set OCTOPREVIEW_MOVE_SAMPLE to a config.json
    /// and the round trip runs on it, saying what it carried. Nothing otherwise.
    /// </summary>
    // ---- the settings file itself (28.12) ----------------------------------------------

    [Fact]
    public void TheSettingsFileItselfReadsAsOursAndSaysWhatItHolds()
    {
        var config = Setup();
        var bare = Path.Combine(_dir, "kept", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(bare)!);
        File.WriteAllText(bare, config.Snapshot());

        Assert.True(SettingsMove.LooksOurs(bare));
        var package = SettingsMove.ReadAny(bare);

        Assert.Equal(bare, package.Path);
        Assert.Equal(1, package.Profiles);   // settings read always have the one profile they are in
        Assert.Equal(1, package.Groups);
        Assert.Equal(2, package.Pilots);
        Assert.Equal(0, package.Sounds);

        var said = SettingsMove.Describe(package).Split('\n');
        Assert.Equal(L.T("MoveWillReplace"), said[0]);
        Assert.Contains("  " + L.T("MoveHoldsGroups", 1), said);
        Assert.Contains("  " + L.T("MoveHoldsPilots", 2), said);
        Assert.Equal(L.T("MoveKeepsCurrent"), said[^1]);
    }

    [Fact]
    public void AnotherToolsFileAndABrokenOneAreNotOurs()
    {
        var eveO = Path.Combine(_dir, "EVE-O Preview.json");
        File.WriteAllText(eveO, """{ "ConfigVersion": 1, "FlatLayout": { "EVE - Fake Pilot 17": "10, 20" }, "Profiles": 3 }""");
        var broken = Path.Combine(_dir, "broken.json");
        File.WriteAllText(broken, "{ not json");

        Assert.False(SettingsMove.LooksOurs(eveO));
        Assert.False(SettingsMove.LooksOurs(broken));
        Assert.False(SettingsMove.LooksOurs(Path.Combine(_dir, "nothing-here.json")));
        Assert.Throws<InvalidDataException>(() => SettingsMove.ReadAny(eveO));
    }

    [Fact]
    public void AZipIsOursToReadWhateverItIsNamed()
    {
        var zip = Path.Combine(_dir, "backup.bin");
        SettingsMove.Export(Setup(), zip);

        Assert.True(SettingsMove.LooksOurs(zip));
        Assert.Equal(2, SettingsMove.ReadAny(zip).Pilots);
    }

    [Fact]
    public void AnOldUnsignedFilePutInPlaceIsNotRepairedFromTheSettingsItReplaced()
    {
        // The settings in use, saved and signed the usual way, with a choice the old file knows nothing of.
        var target = Path.Combine(_dir, "pc", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var current = Setup();
        current.CloseToTray = false;
        File.WriteAllText(target, current.Snapshot());
        File.WriteAllText(ConfigRepair.SignedCopyOf(target), current.Snapshot());

        // An old copy, as a build from before the signing left it: unsigned, and without that field.
        var old = System.Text.Json.Nodes.JsonNode.Parse(Setup().Snapshot())!.AsObject();
        old.Remove(nameof(AppConfig.SavedBy));
        old.Remove(nameof(AppConfig.CloseToTray));
        var bare = Path.Combine(_dir, "old-copy.json");
        File.WriteAllText(bare, old.ToJsonString());

        SettingsMove.Apply(SettingsMove.ReadAny(bare), target);
        var after = AppConfig.Load(target);

        // The file's own answer - none, so the default - and not the one of the settings it replaced.
        Assert.True(after.CloseToTray);
    }

    [Fact]
    public void ARealSetupSurvivesTheTrip()
    {
        var sample = Environment.GetEnvironmentVariable("OCTOPREVIEW_MOVE_SAMPLE");
        if (string.IsNullOrEmpty(sample) || !File.Exists(sample)) return;

        var copy = Path.Combine(_dir, "old-pc", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(sample, copy);
        var before = AppConfig.Load(copy);

        var zip = Path.Combine(_dir, SettingsMove.SuggestedName(DateTime.Now));
        var sounds = SettingsMove.Export(before, zip);
        var package = SettingsMove.Read(zip);

        var target = Path.Combine(_dir, "new-pc", "config.json");
        SettingsMove.Apply(package, target);
        var after = AppConfig.FromJson(File.ReadAllText(target));

        Assert.Equal(before.Profiles.Select(p => p.Name), after.Profiles.Select(p => p.Name));
        Assert.Equal(before.CharacterGroups.Select(g => g.Name + ":" + string.Join(",", g.Members)), after.CharacterGroups.Select(g => g.Name + ":" + string.Join(",", g.Members)));
        Assert.Equal(before.KnownCharacters, after.KnownCharacters);
        Assert.Equal(before.AccountNames, after.AccountNames);
        Assert.Equal(before.Alerts.Count, after.Alerts.Count);
        Assert.Equal(before.Hotkeys.Select(h => h.Action + "=" + h.Gesture), after.Hotkeys.Select(h => h.Action + "=" + h.Gesture));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "octo-move-sample.txt"),
            $"zip {new FileInfo(zip).Length} bytes, sounds {sounds}; profiles {package.Profiles}, groups {package.Groups}, pilots {package.Pilots}, accounts {package.Accounts}, rules on {package.Rules}");
    }
}
