using System.Collections.Generic;
using System.IO;
using System.Reflection;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// A config written by the build somebody has today, opened by the build they
/// will install in half a year.
///
/// This is the failure that does not announce itself. A field added later is
/// simply absent from the old file, and an absent number in JSON is zero - so
/// a volume added carelessly makes every alert silent on the day of the update,
/// a scale makes every preview vanish, a colour makes every frame black. The
/// player does not see a broken config; they see a tool that stopped working
/// and no reason for it.
///
/// So the shapes of old configs are kept here as files and loaded on every
/// build from now on. The assertions are not about their contents but about
/// what must be true of any config the tool is willing to run on.
/// </summary>
public sealed class OldConfigsTests
{
    private static string Fixture(string name)
    {
        var here = Path.GetDirectoryName(typeof(OldConfigsTests).Assembly.Location)!;
        return Path.Combine(here, "Fixtures", name);
    }

    public static IEnumerable<object[]> Shapes() => new[]
    {
        new object[] { "pre-profiles.json" },
        new object[] { "build18.json" },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AnOldConfigStillComesUpAsAWorkingSetup(string name)
    {
        using var dir = new TempFolder("octo-old");
        var path = dir.File("config.json");
        File.Copy(Fixture(name), path);

        var config = AppConfig.Load(path);

        // A profile in force, and the active id pointing at it.
        Assert.NotEmpty(config.Profiles);
        Assert.Equal(config.Active.Id, config.ActiveProfileId);
        Assert.Contains(config.Profiles, p => p.Protected);

        // Alerts that can actually be heard and seen. The rules a build adds
        // later arrive with their defaults rather than as silence.
        Assert.NotEmpty(config.Alerts);
        Assert.All(config.Alerts, rule =>
        {
            Assert.InRange(rule.Volume, 1, 100);
            Assert.InRange(rule.Look.PeriodMs, AlertLook.MinPeriodMs, 10_000);

            // A word at zero per cent is a word nobody sees - the same trap as
            // a volume at zero, one field along.
            Assert.InRange(rule.Look.WordScale, 25, 300);
            Assert.False(string.IsNullOrWhiteSpace(rule.Kind));
        });

        Assert.InRange(config.AlertVolume, 1, 100);

        // Previews that have a size and a colour rather than none.
        Assert.InRange(config.Preview.Scale, PreviewSettings.MinScale, PreviewSettings.MaxScale);
        Assert.False(string.IsNullOrWhiteSpace(config.Preview.FrameColour));
        Assert.False(string.IsNullOrWhiteSpace(config.Preview.ActiveColour));
        Assert.InRange((int)config.Preview.Opacity, 1, 255);

        // Nothing in the layout is null, whatever the file did or did not say.
        Assert.NotNull(config.Placements);
        Assert.NotNull(config.BlankPlacements);
        Assert.NotNull(config.CompactPlacements);
        Assert.NotNull(config.PinnedRegions);

        // Every group a profile claims exists, and every group has an id.
        Assert.All(config.CharacterGroups, g => Assert.False(string.IsNullOrWhiteSpace(g.Id)));
        Assert.All(config.Profiles, p => Assert.All(p.Groups,
            id => Assert.Contains(config.CharacterGroups, g => g.Id == id)));
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void WhatTheOldConfigSaidIsStillTheirsAfterwards(string name)
    {
        using var dir = new TempFolder("octo-old");
        var path = dir.File("config.json");
        File.Copy(Fixture(name), path);

        var config = AppConfig.Load(path);

        // The player's own choices survive the migration rather than being
        // replaced by defaults - which is the other way this can go wrong, and
        // the quieter one.
        Assert.Contains(config.CharacterGroups, g => g.Name == "Belts");
        Assert.Equal("ru", config.Language);
        Assert.Contains("Fake Pilot 14", config.Active.Placements.Keys);
    }

    [Fact]
    public void ANumberThatMeansOffMustNotBeWhatAMissingFieldGives()
    {
        // The rule this whole file exists for, stated where it can be read: a
        // setting whose zero means "off", "silent" or "invisible" has to carry
        // its own default, or the day it is added is the day every existing
        // config turns it off.
        using var dir = new TempFolder("octo-old");
        var path = dir.File("config.json");
        File.WriteAllText(path, "{ }");

        var config = AppConfig.Load(path);
        var fresh = new AppConfig();

        foreach (var name in new[] { nameof(AppConfig.AlertVolume) })
        {
            var property = typeof(AppConfig).GetProperty(name, BindingFlags.Public | BindingFlags.Instance)!;
            Assert.Equal(property.GetValue(fresh), property.GetValue(config));
        }

        Assert.Equal(fresh.Preview.Scale, config.Preview.Scale);
        Assert.Equal(fresh.Preview.Opacity, config.Preview.Opacity);
        Assert.All(config.Alerts, rule => Assert.NotEqual(0, rule.Volume));
    }
}
