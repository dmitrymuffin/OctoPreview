using System;
using System.Linq;
using OctoPreview.Config;
using OctoPreview.Localization;
using OctoPreview.Logs.Report;
using Xunit;

namespace OctoPreview.Tests.Localization;

/// <summary>
/// The table is the one place in the tool where a mistake is silent: a missing
/// row renders as its own key, and nobody reading the code can see it because
/// a good number of keys are built by joining a prefix to an enum value.
///
/// There were four languages and two of them were guesses nobody who speaks
/// them had read. Two now, both maintained, and this is what keeps them level.
/// </summary>
public sealed class StringTableTests
{
    [Fact]
    public void EveryRowHasBothLanguagesAndNeitherIsEmpty()
    {
        var langs = Enum.GetValues<Language>().Length;
        Assert.Equal(2, langs);

        var wrong = L.All
            .Where(row => row.Value.Length != langs || row.Value.Any(string.IsNullOrWhiteSpace))
            .Select(row => row.Key)
            .ToList();

        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("Blink")]
    [InlineData("Anchor")]
    [InlineData("Period")]
    [InlineData("Kind")]
    [InlineData("WordAt")]
    public void TheKeysBuiltFromEnumsAllExist(string prefix)
    {
        var values = prefix switch
        {
            "Blink"  => Enum.GetValues<Blink>().Select(v => v.ToString()),
            "Anchor" => Enum.GetValues<PreviewAnchor>().Select(v => v.ToString()),
            "Period" => Enum.GetValues<ReportPeriod>().Select(v => v.ToString()),
            "WordAt" => Enum.GetValues<AlertLook.WordPlace>().Select(v => v.ToString()),
            _        => AppConfig.DefaultAlerts().Select(r => r.Kind),
        };

        var missing = values.Where(v => !L.All.ContainsKey(prefix + v)).ToList();
        Assert.Empty(missing);
    }

    /// <summary>
    /// Owner, 28.12: crops exist in developer mode only, so a text everyone
    /// reads does not name them. These are the texts only the developer meets.
    /// </summary>
    [Fact]
    public void CropsAreNamedOnlyInTextsOfDeveloperMode()
    {
        var developer = new[]
        {
            "CropRegion", "RegionClickThrough", "RegionShowAlerts", "KeyToggleCrops", "HideCropsActive",
            "HideCropsInactive", "CropCount", "MinimisedTitle", "CropsDeveloper", "CropsHint",
            "ProfileClearHintCrops", "ProfileResetBodyCrops", "ResetAllBodyCrops",
        };

        var named = L.All
            .Where(pair => pair.Value[0].Contains("crop", StringComparison.OrdinalIgnoreCase)
                        || pair.Value[1].Contains("кроп", StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key)
            .Except(developer)
            .ToList();

        Assert.Empty(named);
    }

    [Fact]
    public void ALanguageThisBuildNoLongerHasFallsBackToEnglish()
    {
        // Somebody's config still says zh from the build that offered it.
        Assert.Equal(Language.English, L.Parse("zh"));
        Assert.Equal(Language.Russian, L.Parse("ru"));
        Assert.Equal("en", L.CodeOf(L.Parse("es")));
    }
}
