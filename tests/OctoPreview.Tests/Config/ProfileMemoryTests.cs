using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// What a profile is supposed to remember, checked against what it actually
/// carries - places, captions, sizes, colours, crops, and now where the compact
/// lists sit and how wide they are.
///
/// Every one of these is a thing somebody arranged by hand for an evening, and
/// the failure is always the same shape: it comes back one notch wrong, or in
/// the default corner, and nobody can say when it happened.
/// </summary>
public sealed class ProfileMemoryTests
{
    private static AppConfig Arranged(string path)
    {
        var c = AppConfig.Load(path);

        c.Placements["Fake Pilot 14"] = new PreviewPlacement
        {
            Left = 964, Top = 87, Positioned = true, Label = "logi", Scale = 40,
        };

        // The corner, which used to be indistinguishable from "never placed".
        c.Placements["Fake Pilot 24"] = new PreviewPlacement { Left = 0, Top = 0, Positioned = true };

        c.ClientFrameColours["Fake Pilot 14"] = "#FFFFD54A";
        c.ClientActiveColours["Fake Pilot 14"] = "#FF5AAAFF";

        c.CompactPlacements["belts"] = new PreviewPlacement
        {
            Left = 40, Top = 300, Width = 320, Positioned = true,
        };

        return c;
    }

    [Fact]
    public void PlacesCaptionsSizesColoursAndListsAllComeBack()
    {
        using var dir = new TempFolder("octo-memory");
        var path = dir.File("config.json");

        Arranged(path).Save(path);
        var back = AppConfig.Load(path);

        var pilot = back.Placements["Fake Pilot 14"];
        Assert.Equal(964, pilot.Left);
        Assert.Equal("logi", pilot.Label);
        Assert.Equal(40, pilot.Scale);
        Assert.True(pilot.Positioned);

        Assert.True(back.Placements["Fake Pilot 24"].Positioned);
        Assert.Equal("#FFFFD54A", back.ClientFrameColours["Fake Pilot 14"]);
        Assert.Equal("#FF5AAAFF", back.ClientActiveColours["Fake Pilot 14"]);

        var list = back.CompactPlacements["belts"];
        Assert.Equal(40, list.Left);
        Assert.Equal(300, list.Top);
        Assert.Equal(320, list.Width);
    }

    [Fact]
    public void ACopyOfAProfileTakesTheListsWithIt()
    {
        using var dir = new TempFolder("octo-memory");
        var c = Arranged(dir.File("config.json"));

        var roam = c.AddProfile("Roam");
        c.SwitchTo(roam.Id);

        // A new profile is a copy of the setup you are in - all of it. The
        // lists were left behind at first, so a copied profile opened them in
        // the default corner and the player had to arrange them again.
        var list = Assert.Contains("belts", (System.Collections.Generic.IDictionary<string, PreviewPlacement>)roam.CompactPlacements);
        Assert.Equal(320, list.Width);

        // By value: moving the copy's list must not move the original's.
        c.CompactPlacements["belts"].Left = 900;
        Assert.Equal(40, c.Profiles[0].CompactPlacements["belts"].Left);
    }

    [Fact]
    public void ResetEmptiesTheListsTogetherWithEverythingElse()
    {
        using var dir = new TempFolder("octo-memory");
        var c = Arranged(dir.File("config.json"));

        c.ResetProfile(c.Active.Id);

        Assert.Empty(c.Placements);
        Assert.Empty(c.CompactPlacements);
    }
}
