using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// 29.11: a September build was started and saved the settings; it knew no
/// accounts, so every pilot's account, the account names and places went, and
/// the next build had nothing left to keep. Builds from before the signed
/// settings cannot be changed now - so every save keeps a signed copy, and an
/// unsigned file beside it gets back what the old build dropped.
/// </summary>
public sealed class OldBuildRepairTests
{
    /// <summary>What a September build leaves: no signature, no accounts, a group renamed in it, a field it knew written back.</summary>
    private static void SaveAsAnOldBuild(string path)
    {
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        json.Remove(nameof(AppConfig.SavedBy));
        json.Remove(nameof(AppConfig.PilotAccounts));
        json.Remove(nameof(AppConfig.AccountNames));
        foreach (var profile in json["Profiles"]!.AsArray()) profile!.AsObject().Remove("AccountPlacements");
        json["CharacterGroups"]![0]!["Name"] = "Renamed in the old build";
        File.WriteAllText(path, json.ToJsonString());
    }

    [Fact]
    public void AccountsDroppedByAnOldBuildComeBackAndItsOwnChangesStay()
    {
        using var dir = new TempFolder("octo-oldbuild");
        var path = dir.File("config.json");
        var config = AppConfig.Load(path);
        config.AddCharacterGroup("Main");
        config.AssignPilotToAccount("Nebo", "account:42");
        config.AccountNames["account:42"] = "Main account";
        config.Save();
        Assert.True(File.Exists(ConfigRepair.SignedCopyOf(path)));

        SaveAsAnOldBuild(path);

        config = AppConfig.Load(path);
        Assert.Equal("account:42", config.PilotAccounts["Nebo"]);
        Assert.Equal("Main account", config.AccountNames["account:42"]);
        Assert.Equal("Renamed in the old build", config.CharacterGroups.Single().Name);
        Assert.True(File.Exists(ConfigRepair.BeforeRepairOf(path)));
        Assert.DoesNotContain("PilotAccounts", File.ReadAllText(ConfigRepair.BeforeRepairOf(path)));
    }

    [Fact]
    public void ASignedFileIsReadAsItIs()
    {
        using var dir = new TempFolder("octo-signed");
        var path = dir.File("config.json");
        var config = AppConfig.Load(path);
        config.AssignPilotToAccount("Nebo", "account:42");
        config.Save();

        // A build that signs its settings took the pilot off the account: that is a choice, not a loss.
        config.UnlinkPilotFromAccount("Nebo");
        var signedCopy = File.ReadAllText(ConfigRepair.SignedCopyOf(path));
        config.Save();
        File.WriteAllText(ConfigRepair.SignedCopyOf(path), signedCopy);

        config = AppConfig.Load(path);
        Assert.False(config.PilotAccounts.ContainsKey("Nebo"));
        Assert.False(File.Exists(ConfigRepair.BeforeRepairOf(path)));
    }

    [Theory]
    [InlineData("""{"A":1}""", """{"A":1,"B":2,"SavedBy":"x"}""", "B")]
    [InlineData("""{"P":[{"Id":"p1","X":1}]}""", """{"P":[{"Id":"p1","X":5,"Y":2}],"SavedBy":"x"}""", "P[p1]/Y")]
    [InlineData("""{"O":{"K":1}}""", """{"O":{"K":9,"L":{"M":1}},"SavedBy":"x"}""", "O/L")]
    public void OnlyWhatIsMissingIsPutBack(string file, string signed, string restored)
    {
        var repaired = ConfigRepair.Repair(file, signed);
        Assert.NotNull(repaired);
        Assert.Equal(new[] { restored }, repaired!.Value.Restored);

        var json = JsonNode.Parse(repaired.Value.Json)!;
        Assert.Null(json["SavedBy"]);
        if (json["A"] is { } a) Assert.Equal(1, (int)a);
        if (json["P"] is { } p) Assert.Equal(1, (int)p[0]!["X"]!);
        if (json["O"] is { } o) Assert.Equal(1, (int)o["K"]!);
    }

    [Theory]
    [InlineData("""{"A":1,"SavedBy":"0.2.0-beta build 140"}""", """{"A":1,"B":2,"SavedBy":"x"}""")]
    [InlineData("""{"A":1}""", """{"A":1,"B":2}""")]
    [InlineData("""{"A":1}""", """{"A":1,"SavedBy":"x"}""")]
    [InlineData("""{"A":1}""", """not json""")]
    public void NothingIsDoneWhenTheFileIsSignedOrTheCopyIsNotOrNothingIsMissing(string file, string signed) =>
        Assert.Null(ConfigRepair.Repair(file, signed));
}
