using System;
using System.IO;
using System.Linq;
using OctoPreview.Config;
using OctoPreview.Import;
using OctoPreview.Localization;
using Xunit;

namespace OctoPreview.Tests.Import;

/// <summary>
/// The settings of EVE-O Preview and EVE-X Preview, read into a profile of its
/// own: places, size, opacity, the active frame, rotations and their keys - the
/// shipped examples left out, and the current setup left alone.
/// </summary>
public sealed class ForeignConfigTests
{
    private const string EveO = """
    {
      "ConfigVersion": 1,
      "CycleGroup1ForwardHotkeys": [ "F14", "Control+F14" ],
      "CycleGroup1BackwardHotkeys": [ "F13" ],
      "CycleGroup1ClientsOrder": { "EVE - Bravo": 2, "EVE - Alpha": 1, "EVE - Example DPS Toon 3": 3 },
      "CycleGroup2ForwardHotkeys": [ "" ],
      "CycleGroup2BackwardHotkeys": [ "" ],
      "CycleGroup2ClientsOrder": { "EVE - Example Logi Toon 1": 1 },
      "CycleGroup3ClientsOrder": { "EVE - cycle group 3": 1 },
      "PerClientThumbnailSize": { "EVE - Example Toon 1": "200, 200", "EVE - Bravo": "300, 170" },
      "ThumbnailsOpacity": 0.73,
      "MinimizeInactiveClients": true,
      "EnablePerClientThumbnailLayouts": false,
      "ThumbnailSize": "192, 108",
      "EnableActiveClientHighlight": true,
      "ActiveClientHighlightColor": "128, 128, 255",
      "FlatLayout": { "EVE - Alpha": "292, 23", "EVE - Bravo": "485, 24" },
      "ClientLayout": { "EVE - Alpha": { "X": -8, "Y": -8, "Width": 3456, "Height": 1408, "IsMaximized": true } },
      "ClientHotkey": {}
    }
    """;

    private const string EveX = """
    {
      "_Profiles": {
        "Default": { "Thumbnail Positions": {}, "Hotkey Groups": {} },
        "mining": {
          "Client Possitions": {},
          "Client Settings": { "MinimizeInactiveClients": 1 },
          "Hotkey Groups": {
            "PI ALL": { "BackwardsHotkey": "", "Characters": [ "Alpha", "Bravo", "Charlie" ], "ForwardsHotkey": "XBUTTON1" },
            "Scout":  { "BackwardsHotkey": "^F2", "Characters": [ "Charlie" ], "ForwardsHotkey": "Xbutton1 & 1" }
          },
          "Hotkeys": [ { "Example Name1": "1" }, { "Example Name2": "ctrl & 1" } ],
          "Thumbnail Positions": {
            "Alpha":   { "height": 80, "width": 150, "x": 799, "y": 2 },
            "Bravo":   { "height": 80, "width": 150, "x": 949, "y": 2 },
            "Charlie": { "height": 160, "width": 300, "x": 1099, "y": 82 }
          },
          "Thumbnail Settings": { "ShowClientHighlightBorder": 1, "ClientHighligtColor": "#E36A0D", "ThumbnailOpacity": 80 }
        }
      },
      "global_Settings": { "LastUsedProfile": "mining", "ThumbnailStartLocation": { "width": "150", "height": "80", "x": "400", "y": "10" } }
    }
    """;

    private static string Write(TempFolder dir, string name, string text)
    {
        var path = dir.File(name);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void EveOGivesPlacesSizeOpacityFrameAndTheRotationsWithoutTheExamples()
    {
        using var dir = new TempFolder("octo-import");
        var plan = ForeignConfig.Read(Write(dir, "EVE-O Preview.json", EveO));

        Assert.Equal("EVE-O Preview", plan.Source);
        Assert.Equal(new[] { "Alpha", "Bravo" }, plan.Previews.Select(p => p.Pilot));
        Assert.Equal((292d, 23d), (plan.Previews[0].Left, plan.Previews[0].Top));
        Assert.Equal(300, plan.Previews[1].Width);            // its own size
        Assert.Equal(192, plan.Width);
        Assert.Equal(0.73, plan.Opacity!.Value, 3);
        Assert.Equal((byte)128, plan.Active!.Value.R);

        var group = Assert.Single(plan.Groups);                // the example-only groups are not rotations
        Assert.Equal(new[] { "Alpha", "Bravo" }, group.Members);   // in their order, examples out
        Assert.Equal("F14", group.Next);
        Assert.Equal("F13", group.Previous);

        Assert.Contains(L.T("ImportMinimise"), plan.NotCarried);
        Assert.Contains(L.T("ImportClientWindows"), plan.NotCarried);
    }

    [Fact]
    public void EveXGivesItsLastProfileAndTranslatesAutoHotkey()
    {
        using var dir = new TempFolder("octo-import");
        var plan = ForeignConfig.Read(Write(dir, "EVE-X-Preview.json", EveX));

        Assert.Equal("mining", plan.Profile);
        Assert.Equal(new[] { "Default" }, plan.OtherProfiles);
        Assert.Equal(3, plan.Previews.Count);
        Assert.Equal(150, plan.Width);                         // the size most of them had
        Assert.Equal(0.8, plan.Opacity!.Value, 3);

        var all = plan.Groups.Single(g => g.Name == "PI ALL");
        Assert.Equal("Mouse4", all.Next);
        Assert.Null(all.Previous);

        var scout = plan.Groups.Single(g => g.Name == "Scout");
        Assert.Null(scout.Next);                               // a chord has no equivalent here
        Assert.Equal("Ctrl+F2", scout.Previous);
        Assert.Contains(plan.NotCarried, n => n.Contains("Xbutton1 & 1"));
    }

    [Theory]
    [InlineData("XBUTTON1", "Mouse4")]
    [InlineData("XButton2", "Mouse5")]
    [InlineData("^XButton1", "Ctrl+Mouse4")]
    [InlineData("+!F3", "Alt+Shift+F3")]
    [InlineData("1", "D1")]
    [InlineData("~MButton", "Mouse3")]
    public void AutoHotkeyKeysBecomeGestures(string ahk, string expected)
    {
        Assert.Equal(expected, ForeignConfig.AhkKey(ahk));
    }

    [Fact]
    public void TheImportIsAProfileOfItsOwnAndTheCurrentOneIsLeftAlone()
    {
        using var dir = new TempFolder("octo-import");
        var plan = ForeignConfig.Read(Write(dir, "EVE-X-Preview.json", EveX));

        var config = new AppConfig();

        config.Placements["Alpha"] = new PreviewPlacement { Left = 5, Top = 5, Positioned = true, Label = "boss" };
        var before = config.Active;
        var groupsBefore = config.CharacterGroups.Select(g => g.Id).ToHashSet();

        var profile = ForeignImport.Apply(config, plan, ForeignImport.ProfileName(plan));

        Assert.Same(before, config.Active);                    // not switched by itself: the host does that
        Assert.Equal(5, config.Placements["Alpha"].Left);       // the current profile's place untouched
        Assert.Equal("EVE-X Preview: mining", profile.Name);
        Assert.Equal(799, profile.Placements["Alpha"].Left);
        Assert.Equal("boss", profile.Placements["Alpha"].Label);    // what it had stays
        Assert.Null(profile.Placements["Alpha"].Scale);             // the common size
        Assert.Equal(PreviewSettings.ScaleForWidth(300), profile.Placements["Charlie"].Scale);
        Assert.Equal(PreviewSettings.ScaleForWidth(150), profile.Scale);
        Assert.Equal((byte)204, profile.Opacity);

        var imported = config.CharacterGroups.Where(g => !groupsBefore.Contains(g.Id)).ToList();
        Assert.Equal(new[] { "PI ALL", "Scout" }, imported.Select(g => g.Name).OrderBy(n => n));
        Assert.All(imported, g => Assert.Contains(g.Id, profile.Groups));
        Assert.DoesNotContain(imported, g => before.Groups.Contains(g.Id));   // the current profile does not get them
    }

    [Fact]
    public void ScaleForWidthIsTheInverseOfWidthForScale()
    {
        for (var scale = PreviewSettings.MinScale; scale <= PreviewSettings.MaxScale; scale++)
            Assert.Equal(scale, PreviewSettings.ScaleForWidth(PreviewSettings.WidthForScale(scale)));
    }

    /// <summary>The owner's own files, when the run points at them: read and described, nothing written.</summary>
    [Fact]
    public void RealFilesReadWhenGiven()
    {
        foreach (var variable in new[] { "OCTOPREVIEW_IMPORT_EVEO", "OCTOPREVIEW_IMPORT_EVEX" })
        {
            var path = Environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrEmpty(path)) continue;

            var language = L.Current;
            L.Current = L.Parse("ru");
            try { File.WriteAllText(path + ".described.txt", ForeignImport.Describe(ForeignConfig.Read(path))); }
            finally { L.Current = language; }
        }
    }
}
