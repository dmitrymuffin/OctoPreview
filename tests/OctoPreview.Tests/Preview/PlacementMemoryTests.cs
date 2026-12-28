using System.IO;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// Where a preview was put has to come back, including when where it was put
/// is the corner of the screen.
///
/// A place of exactly 0,0 used to mean "no place": a placement record is made
/// for a caption or a size long before anybody drags the window, so something
/// had to stand for "never positioned". The corner is a real place - it is
/// where a tidy player puts the first preview - and one parked there quietly
/// went back into the stack on the next start.
/// </summary>
public sealed class PlacementMemoryTests
{
    [Fact]
    public void TheCornerOfTheScreenIsAPlaceLikeAnyOther()
    {
        using var dir = new TempFolder("octo-places");
        var path = dir.File("config.json");

        var config = AppConfig.Load(path);
        config.Placements["Corner Pilot"] = new PreviewPlacement { Left = 0, Top = 0, Positioned = true };
        config.Save(path);

        var back = AppConfig.Load(path);
        var corner = back.Placements["Corner Pilot"];

        Assert.True(corner.Positioned);
        Assert.Equal(0, corner.Left);
        Assert.Equal(0, corner.Top);
    }

    [Fact]
    public void APlacementRecordMadeForACaptionIsNotAPlace()
    {
        using var dir = new TempFolder("octo-places");
        var path = dir.File("config.json");

        // What the tool writes when somebody only renames a preview.
        File.WriteAllText(path, """
            { "Profiles": [ { "Id": "p", "Name": "Default", "Protected": true,
              "Placements": { "Named Pilot": { "Label": "logi" } } } ],
              "ActiveProfileId": "p" }
            """);

        Assert.False(AppConfig.Load(path).Placements["Named Pilot"].Positioned);
    }

    [Fact]
    public void AConfigFromBeforeTheFlagKeepsItsLayout()
    {
        using var dir = new TempFolder("octo-places");
        var path = dir.File("config.json");

        File.WriteAllText(path, """
            { "Profiles": [ { "Id": "p", "Name": "Default", "Protected": true,
              "Placements": { "Old Pilot": { "Left": 964, "Top": 87 } },
              "BlankPlacements": { "2": { "Left": 160, "Top": 0 } } } ],
              "ActiveProfileId": "p" }
            """);

        var config = AppConfig.Load(path);

        Assert.True(config.Placements["Old Pilot"].Positioned);
        Assert.Equal(964, config.Placements["Old Pilot"].Left);
        Assert.True(config.BlankPlacements["2"].Positioned);
    }
}
