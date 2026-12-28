using System.IO;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// A settings file somebody edited by hand parses and yet holds nothing the
/// tool can work with. That used to be a crash before the window existed -
/// and a process left holding the single-instance claim with no window to
/// show, so every later launch quietly gave up.
/// </summary>
public sealed class HandEditedConfigTests
{
    [Fact]
    public void NullListsAreTakenAsEmptyOnes()
    {
        using var dir = new TempFolder("octo-hand");
        var path = dir.File("config.json");
        File.WriteAllText(path, """
            {
              "Alerts": null,
              "CharacterGroups": [ { "Name": "Logi", "Members": null, "Skipped": null } ],
              "Profiles": [ { "Name": "Default", "Placements": null, "Groups": null } ],
              "KnownCharacters": null,
              "Preview": null
            }
            """);

        var config = AppConfig.Load(path);

        Assert.NotEmpty(config.Alerts);                      // the defaults arrived
        Assert.Single(config.CharacterGroups);
        Assert.Empty(config.CharacterGroups[0].Members);
        Assert.Single(config.Profiles);
        Assert.NotNull(config.Active.Placements);
        Assert.NotNull(config.Preview);
        Assert.False(File.Exists(Path.Combine(dir.Path, "config.broken.json")));   // it was usable after all
    }

    [Fact]
    public void AFileTheToolCannotMakeSenseOfIsKeptBesideAndStartedOver()
    {
        using var dir = new TempFolder("octo-hand");
        var path = dir.File("config.json");

        // Parses as JSON, but the profile list is not a list.
        File.WriteAllText(path, """{ "Profiles": "not a list" }""");

        var config = AppConfig.Load(path);

        Assert.NotEmpty(config.Profiles);
        Assert.True(File.Exists(Path.Combine(dir.Path, "config.broken.json")));
    }

    [Fact]
    public void AFileThatDoesNotParseIsStartedFromTheSignedCopy()
    {
        using var dir = new TempFolder("octo-signed-start");
        var path = dir.File("config.json");
        var saved = AppConfig.Load(path);
        saved.KnownCharacters.Add("Fake Pilot");
        saved.Save();
        ConfigWriter.Flush();
        Assert.True(File.Exists(Path.Combine(dir.Path, "config.signed.json")));

        // A power cut between the rename and the data: the right length, all zeroes.
        File.WriteAllBytes(path, new byte[new FileInfo(path).Length]);

        var config = AppConfig.Load(path);

        Assert.Contains("Fake Pilot", config.KnownCharacters);
        Assert.True(File.Exists(Path.Combine(dir.Path, "config.broken.json")));
    }

    [Fact]
    public void AFileHeldByAnotherProgramIsNotTakenForABrokenOne()
    {
        using var dir = new TempFolder("octo-held");
        var path = dir.File("config.json");
        var saved = AppConfig.Load(path);
        saved.KnownCharacters.Add("Fake Pilot");
        saved.Save();
        ConfigWriter.Flush();

        AppConfig config;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            config = AppConfig.Load(path);

        Assert.Contains("Fake Pilot", config.KnownCharacters);                        // the signed copy
        Assert.False(File.Exists(Path.Combine(dir.Path, "config.broken.json")));      // nothing was broken
    }
}
