using System.IO;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// The one button in the window that throws away everything a player has
/// arranged - and the copy that makes pressing it by mistake survivable.
///
/// Everything lives in one file: every preview's place, the groups and their
/// keys, the profiles, the colours, the alert rules. docs/journal.md remembers what
/// a destructive action aimed at the wrong config cost once, so this one is
/// tested rather than trusted.
/// </summary>
public sealed class ResetTests
{
    private static AppConfig Arranged(string path)
    {
        var config = AppConfig.Load(path);

        config.Placements["Fake Pilot 14"] = new PreviewPlacement { Left = 964, Top = 87, Positioned = true };
        config.ClientFrameColours["Fake Pilot 14"] = "#FFFFD54A";
        config.AddCharacterGroup("Belts");
        config.Preview.Scale = 63;
        config.AlertVolume = 40;
        config.Save(path);

        return config;
    }

    [Fact]
    public void EverythingGoesBackToHowItComesOutOfTheBox()
    {
        using var dir = new TempFolder("octo-reset");
        var path = dir.File("config.json");
        Arranged(path);

        AppConfig.ResetToDefaults(path);

        var back = AppConfig.Load(path);

        Assert.Empty(back.Placements);
        Assert.Empty(back.ClientFrameColours);
        Assert.Empty(back.CharacterGroups);
        Assert.Equal(new PreviewSettings().Scale, back.Preview.Scale);
        Assert.Equal(100, back.AlertVolume);

        // And it is a working config rather than an empty file: the rules are
        // there, so somebody who resets is not left without alerts.
        Assert.NotEmpty(back.Alerts);
        Assert.Single(back.Profiles);
    }

    [Fact]
    public void WhatWasThereIsWrittenDownBeside()
    {
        using var dir = new TempFolder("octo-reset");
        var path = dir.File("config.json");
        Arranged(path);

        var backup = AppConfig.NextBackupName(path);   // config.old1.json, the name the reset will use
        AppConfig.ResetToDefaults(path);

        Assert.True(File.Exists(backup), "the settings were thrown away without a copy");

        // Readable as a config, not merely present: the way back is to rename
        // this file, so it has to survive being loaded.
        var old = AppConfig.Load(backup);

        Assert.Equal(964, old.Placements["Fake Pilot 14"].Left);
        Assert.Equal("#FFFFD54A", old.ClientFrameColours["Fake Pilot 14"]);
        Assert.Equal(63, old.Preview.Scale);
        Assert.Equal(40, old.AlertVolume);
        Assert.Single(old.CharacterGroups);
    }

    [Fact]
    public void EachResetKeepsItsOwnNumberedBackup()
    {
        using var dir = new TempFolder("octo-reset");
        var path = dir.File("config.json");
        Arranged(path);

        var first = AppConfig.NextBackupName(path);    // config.old1.json
        AppConfig.ResetToDefaults(path);               // old1 = the real arrangement, config = defaults
        var second = AppConfig.NextBackupName(path);    // config.old2.json
        AppConfig.ResetToDefaults(path);               // old2 = those defaults

        // The point of numbering: the first reset's backup - the real setup -
        // is NOT lost to the second reset, the way one overwritten copy was.
        Assert.NotEqual(first, second);
        Assert.Equal(964, AppConfig.Load(first).Placements["Fake Pilot 14"].Left);
        Assert.Empty(AppConfig.Load(second).Placements);
    }
}
