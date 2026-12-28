using System.IO;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// What a profile is: a whole setup - layout, sizes, colours, crops and which
/// rotations are switched on - that one click puts in force.
///
/// The rule these tests exist to hold down is that the live settings are the
/// active profile's settings, not a copy of them. Everything the player edits
/// while a profile is in force belongs to that profile and to no other, and
/// switching away must leave it exactly as it was.
/// </summary>
public sealed class ProfileTests
{
    [Fact]
    public void AGroupsColourAndCompactBelongToEachProfileSeparately()
    {
        using var dir = new TempFolder("octo-groupviews");
        var c = AppConfig.Load(dir.File("config.json"));

        var g = c.AddCharacterGroup("DPS");
        g.Colour = "#FFFF0000";   // the seed a profile starts from
        g.Compact = false;

        // A second setup, made before anything was customised, starts from the seed.
        var tornado = c.AddProfile("Tornado");

        // Customise the group in the setup in force (the default one).
        c.SetGroupFrameColour(g, "#FF00FF00");
        c.SetGroupCompact(g, true);
        Assert.Equal("#FF00FF00", c.GroupFrameColour(g));
        Assert.True(c.GroupCompact(g));

        // The other setup is untouched - it still sees the seed.
        c.SwitchTo(tornado.Id);
        Assert.Equal("#FFFF0000", c.GroupFrameColour(g));
        Assert.False(c.GroupCompact(g));

        // And customising it here does not reach back to the first.
        c.SetGroupFrameColour(g, "#FF0000FF");
        c.SwitchTo(c.Profiles[0].Id);
        Assert.Equal("#FF00FF00", c.GroupFrameColour(g));
    }

    /// <summary>The layout a player would have built: two previews, a crop, a colour, two rotations.</summary>
    private static AppConfig WithLayout(string path, out HotkeyGroup dps, out HotkeyGroup logi)
    {
        var c = AppConfig.Load(path);

        c.Placements["Fake Pilot 14"] = new PreviewPlacement { Left = 964, Top = 87, Scale = 40, Label = "logi" };
        c.Placements["Fake Pilot 24"] = new PreviewPlacement { Left = 100, Top = 100 };
        c.PinnedRegions.Add(new PinnedRegion { Character = "Fake Pilot 14", SourceLeft = 1, SourceTop = 2, SourceWidth = 3, SourceHeight = 4 });
        c.ClientFrameColours["Fake Pilot 14"] = "#FF00FF00";
        c.Preview.Scale = 40;
        c.Preview.Opacity = 200;
        c.Preview.FrameColour = "#FFFF0000";

        dps = new HotkeyGroup { Name = "dps", Members = { "Fake Pilot 14" } };
        logi = new HotkeyGroup { Name = "logi", Members = { "Fake Pilot 24" } };
        c.CharacterGroups.Add(dps);
        c.CharacterGroups.Add(logi);
        c.Active.Groups.Add(dps.Id);

        return c;
    }

    [Fact]
    public void AFreshConfigHasOneProtectedProfileAndForwardsToIt()
    {
        using var dir = new TempFolder("octo-profiles");
        var c = AppConfig.Load(dir.File("config.json"));

        Assert.Single(c.Profiles);
        Assert.True(c.Profiles[0].Protected);
        Assert.Equal("Default", c.Profiles[0].Name);

        Assert.Same(c.Profiles[0], c.Active);
        Assert.Equal(c.Active.Id, c.ActiveProfileId);

        // Not a copy. The live dictionary IS the profile's dictionary, which is
        // what makes every edit land in the right setup without anyone copying.
        Assert.Same(c.Active.Placements, c.Placements);
    }

    [Fact]
    public void ANewProfileIsACopyByValueOfTheOneInForce()
    {
        using var dir = new TempFolder("octo-profiles");
        var c = WithLayout(dir.File("config.json"), out var dps, out var logi);

        var copy = c.AddProfile("Roam");

        Assert.Equal(2, c.Profiles.Count);
        Assert.False(copy.Protected);

        Assert.Equal(87, copy.Placements["Fake Pilot 14"].Top);
        Assert.NotSame(c.Profiles[0].Placements["Fake Pilot 14"], copy.Placements["Fake Pilot 14"]);
        Assert.Equal(40, copy.Placements["Fake Pilot 14"].Scale);
        Assert.Equal("logi", copy.Placements["Fake Pilot 14"].Label);

        Assert.Single(copy.PinnedRegions);
        Assert.NotSame(c.Profiles[0].PinnedRegions[0], copy.PinnedRegions[0]);

        Assert.Equal("#FF00FF00", copy.ClientFrameColours["Fake Pilot 14"]);
        Assert.Equal(40, copy.Scale);
        Assert.Equal((byte)200, copy.Opacity);
        Assert.Equal("#FFFF0000", copy.FrameColour);

        Assert.True(copy.Uses(dps));
        Assert.False(copy.Uses(logi));

        // Adding is not switching: the player asked for a second setup, not to be
        // moved into it mid-fight.
        Assert.Same(c.Profiles[0], c.Active);
    }

    [Fact]
    public void TheActiveFrameColourIsCopiedAndNoneSurvivesTheCopy()
    {
        using var dir = new TempFolder("octo-profiles");
        var c = WithLayout(dir.File("config.json"), out _, out _);

        Assert.Equal(PreviewSettings.DefaultActive, c.Preview.ActiveColour);
        Assert.Equal(PreviewSettings.DefaultActive, c.AddProfile("Roam").ActiveColour);

        c.ClientActiveColours["Fake Pilot 14"] = "#FFABCDEF";
        c.Preview.ActiveColour = "#00000000";          // "none" is a real value, not an absence

        var copy = c.AddProfile("Roam2");
        Assert.Equal("#FFABCDEF", copy.ClientActiveColours["Fake Pilot 14"]);
        Assert.Equal("#00000000", copy.ActiveColour);
    }

    [Fact]
    public void SwitchingCapturesTheDialsIntoTheProfileBeingLeft()
    {
        using var dir = new TempFolder("octo-profiles");
        var path = dir.File("config.json");
        var c = WithLayout(path, out _, out _);
        var copy = c.AddProfile("Roam");

        c.SwitchTo(copy.Id);
        Assert.Same(copy, c.Active);
        Assert.Equal(copy.Id, c.ActiveProfileId);

        c.Placements["Fake Pilot 14"].Top = 347;               // the player dragged the preview
        c.Preview.Scale = 60;                          // and turned the global dial
        c.Preview.FrameColour = "#FF0000FF";
        c.PinnedRegions.Clear();                       // and removed the crop

        // The layout is the profile's own dictionary, so a drag lands in it at
        // once and Default is untouched.
        Assert.Equal(87, c.Profiles[0].Placements["Fake Pilot 14"].Top);
        Assert.Empty(copy.PinnedRegions);
        Assert.Single(c.Profiles[0].PinnedRegions);

        // The four dials are different: they live in Preview and are copied into
        // the profile at a capture point - a save, a switch, or a new profile -
        // not on every notch of a slider that is being dragged.
        Assert.Equal(40, copy.Scale);

        // Leaving captures them, and arriving adopts the other profile's.
        c.SwitchTo(c.Profiles[0].Id);
        Assert.Equal(60, c.Profiles[1].Scale);
        Assert.Equal(40, c.Preview.Scale);
        Assert.Equal("#FFFF0000", c.Preview.FrameColour);
        Assert.Equal(87, c.Placements["Fake Pilot 14"].Top);
        Assert.Single(c.PinnedRegions);

        c.SwitchTo(c.Profiles[0].Id);
        Assert.Equal(40, c.Preview.Scale);             // switching to the one in force is a no-op
    }

    [Fact]
    public void BothProfilesSurviveARestart()
    {
        using var dir = new TempFolder("octo-profiles");
        var path = dir.File("config.json");
        var c = WithLayout(path, out _, out _);
        var copy = c.AddProfile("Roam");

        c.SwitchTo(copy.Id);
        c.Placements["Fake Pilot 14"].Top = 347;
        c.Preview.Scale = 60;
        c.Preview.FrameColour = "#FF0000FF";
        c.PinnedRegions.Clear();
        c.Save(path);

        var loaded = AppConfig.Load(path);
        Assert.Equal(2, loaded.Profiles.Count);
        Assert.Equal("Roam", loaded.Active.Name);

        Assert.Equal(60, loaded.Preview.Scale);
        Assert.Equal("#FF0000FF", loaded.Preview.FrameColour);
        Assert.Equal((byte)200, loaded.Preview.Opacity);

        Assert.Equal(347, loaded.Placements["Fake Pilot 14"].Top);
        Assert.Empty(loaded.PinnedRegions);

        Assert.Equal(87, loaded.Profiles[0].Placements["Fake Pilot 14"].Top);
        Assert.Single(loaded.Profiles[0].PinnedRegions);

        // The pre-profiles shape must not be written back, or the next load would
        // migrate a file that has already been migrated.
        var json = File.ReadAllText(path);
        Assert.True(json.IndexOf("\"Profiles\"", System.StringComparison.Ordinal) <
                    json.IndexOf("\"Placements\"", System.StringComparison.Ordinal));
    }

    [Fact]
    public void TheBaseProfileCannotBeDeletedAndTheLastOneStays()
    {
        using var dir = new TempFolder("octo-profiles");
        var c = WithLayout(dir.File("config.json"), out _, out _);
        var copy = c.AddProfile("Roam");
        c.SwitchTo(copy.Id);
        c.Preview.Scale = 60;

        Assert.False(c.RemoveProfile(c.Profiles[0].Id));

        Assert.True(c.RemoveProfile(copy.Id));
        Assert.Single(c.Profiles);
        Assert.Same(c.Profiles[0], c.Active);
        Assert.Equal(40, c.Preview.Scale);             // and the survivor's dials are adopted

        Assert.False(c.RemoveProfile(c.Profiles[0].Id));
    }

    [Fact]
    public void ResetEmptiesTheLayoutAndTicksEveryRotation()
    {
        using var dir = new TempFolder("octo-profiles");
        var c = WithLayout(dir.File("config.json"), out var dps, out var logi);

        c.ResetProfile(c.Profiles[0].Id);

        Assert.Empty(c.Placements);
        Assert.Empty(c.PinnedRegions);
        Assert.Empty(c.ClientFrameColours);

        Assert.Equal(15, c.Preview.Scale);
        Assert.Equal((byte)204, c.Preview.Opacity);
        Assert.Equal(PreviewSettings.DefaultBackground, c.Preview.FrameColour);

        // A reset setup that quietly had no rotations would be a tool with no
        // hotkeys, and nothing on screen saying why.
        Assert.Contains(dps.Id, c.Active.Groups);
        Assert.Contains(logi.Id, c.Active.Groups);
    }

    [Fact]
    public void AConfigFromBeforeProfilesIsMigratedOnce()
    {
        using var dir = new TempFolder("octo-profiles");
        var path = dir.File("legacy.json");
        File.WriteAllText(path, """
        {
          "Preview": { "Scale": 33, "Opacity": 180, "FrameColour": "#FF123456" },
          "Placements": { "Fake Pilot 14": { "Left": 500, "Top": 60 } },
          "PinnedRegions": [ { "Character": "Fake Pilot 14", "SourceWidth": 10, "SourceHeight": 10 } ],
          "ClientFrameColours": { "Fake Pilot 14": "#FF00FF00" },
          "CharacterGroups": [ { "Id": "", "Name": "old", "Members": [ "Fake Pilot 14" ] } ]
        }
        """);

        var legacy = AppConfig.Load(path);
        Assert.Single(legacy.Profiles);
        Assert.True(legacy.Profiles[0].Protected);

        Assert.Equal(500, legacy.Placements["Fake Pilot 14"].Left);
        Assert.Single(legacy.PinnedRegions);
        Assert.Equal("#FF00FF00", legacy.ClientFrameColours["Fake Pilot 14"]);

        Assert.Equal(33, legacy.Profiles[0].Scale);
        Assert.Equal((byte)180, legacy.Profiles[0].Opacity);
        Assert.Equal("#FF123456", legacy.Profiles[0].FrameColour);
        Assert.Equal(PreviewSettings.DefaultActive, legacy.Preview.ActiveColour);

        // A group with no id cannot be referenced by a profile, so it is given one
        // and ticked - otherwise migrating would silently unbind every hotkey.
        Assert.NotEmpty(legacy.CharacterGroups[0].Id);
        Assert.True(legacy.Active.Uses(legacy.CharacterGroups[0]));

        legacy.Save(path);
        var reloaded = AppConfig.Load(path);
        Assert.Single(reloaded.Profiles);
        Assert.Equal(500, reloaded.Placements["Fake Pilot 14"].Left);
    }

    [Fact]
    public void AnEmptyBackdropFromAnOldConfigBecomesTheDefaultGreyNotNone()
    {
        using var dir = new TempFolder("octo-profiles");
        var path = dir.File("empty.json");
        File.WriteAllText(path, "{ \"Preview\": { \"FrameColour\": \"\" } }");

        Assert.Equal(PreviewSettings.DefaultBackground, AppConfig.Load(path).Preview.FrameColour);
    }

    [Fact]
    public void EmptyGroupIdsInAProfileAreDropped()
    {
        using var dir = new TempFolder("octo-profiles");
        var path = dir.File("ids.json");
        // "x" is a group that exists; the empty one never did. A profile with a
        // real group and a piece of wreckage keeps the first and loses the
        // second - an id that matches no group is dropped as well, and that is
        // the next test rather than this one.
        File.WriteAllText(path, """
        { "Profiles": [ { "Id": "p1", "Name": "D", "Protected": true, "Groups": [ "", "x" ] } ],
          "ActiveProfileId": "p1",
          "CharacterGroups": [ { "Id": "x", "Name": "Real" } ] }
        """);

        var cleaned = AppConfig.Load(path);
        Assert.Equal(new[] { "x" }, cleaned.Active.Groups.ToArray());

    }

    [Fact]
    public void AnIdNoGroupAnswersToIsDroppedAsWell()
    {
        using var dir = new TempFolder("octo-profiles");
        var path = dir.File("ids.json");

        // What deleting a group used to leave behind: a tick on a rotation that
        // is not there, which nobody can see and nobody can clear.
        File.WriteAllText(path, """
        { "Profiles": [ { "Id": "p1", "Name": "D", "Protected": true, "Groups": [ "gone" ] } ],
          "ActiveProfileId": "p1" }
        """);

        Assert.Empty(AppConfig.Load(path).Active.Groups);
    }
}
