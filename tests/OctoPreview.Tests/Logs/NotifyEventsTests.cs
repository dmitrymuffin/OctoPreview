using OctoPreview.Config;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// The three events added after a survey of the two players' gamelogs
/// (85 637 files, sampled one in twenty, every channel): a hold that filled,
/// a rock that ran out, a wormhole that closed behind the ship. Every line is
/// lifted whole from the corpus, in the language the client wrote it.
///
/// The English "resource depleted" line is the one exception: neither player
/// has mined on an English client, so its pattern is written to the client's
/// wording rather than measured against it, and the test says so.
/// </summary>
public sealed class NotifyEventsTests
{
    private const string Pilot = "Test Pilot";

    private static string Line(string channel, string body) =>
        $"[ 2026.09.13 08:14:51 ] ({channel}) {body}";

    [Theory]
    [InlineData("Your Modulated Strip Miner II has completed operations. Ship's cargo hold is full.", "Modulated Strip Miner II")]
    [InlineData("Modulated Strip Miner II* завершил функционирование. Ваш грузовой отсек полон.", "Modulated Strip Miner II")]
    [InlineData("Abyssal Gas Cloud Harvester* завершил функционирование. Ваш грузовой отсек полон.", "Abyssal Gas Cloud Harvester")]
    [InlineData("Gas Cloud Scoop II* завершил функционирование. Ваш грузовой отсек полон.", "Gas Cloud Scoop II")]
    public void AFullHoldIsAFullHold(string body, string module)
    {
        var ev = CombatParser.Parse(Line("notify", body), Pilot);

        Assert.NotNull(ev);
        Assert.Equal(EventKind.HoldFull, ev!.Kind);
        Assert.Equal(module, ev.Module);
    }

    [Theory]
    [InlineData("Strip Miner I* деактивируется, так как добываемый им ресурс обращен в пыль.", "Strip Miner I")]
    [InlineData("Mining Drone I* деактивируется, так как добываемый им ресурс обращен в пыль.", "Mining Drone I")]
    [InlineData("Modulated Strip Miner II* деактивируется, так как добываемый им ресурс обращен в пыль.", "Modulated Strip Miner II")]
    public void ADepletedRockIsDepleted(string body, string module)
    {
        var ev = CombatParser.Parse(Line("notify", body), Pilot);

        Assert.NotNull(ev);
        Assert.Equal(EventKind.Depleted, ev!.Kind);
        Assert.Equal(module, ev.Module);
    }

    [Fact]
    public void TheEnglishDepletedLineIsUnmeasuredButAccepted()
    {
        // Not in the corpus. The client's wording, as best it is known; if a
        // real line ever disagrees, this is the test to change.
        var ev = CombatParser.Parse(Line("notify",
            "Strip Miner I deactivates as the asteroid it was targeting is depleted."), Pilot);

        Assert.NotNull(ev);
        Assert.Equal(EventKind.Depleted, ev!.Kind);
        Assert.Equal("Strip Miner I", ev.Module);
    }

    [Fact]
    public void AModuleStoppingForAnyOtherReasonIsNotDepletion()
    {
        // The same verb, a different reason: a crystal wore out, a missile
        // lost its target. Neither is the rock running out.
        Assert.Null(CombatParser.Parse(Line("notify",
            "Modulated Strip Miner II deactivates due to the destruction of the Variegated Asteroid Mining Crystal Type B II it was fitted with."), Pilot));
        Assert.Null(CombatParser.Parse(Line("notify",
            "Caldari Navy Mjolnir Light Missile deactivates as the item it was targeted at is no longer present."), Pilot));
    }

    [Theory]
    [InlineData("As you pass through the wormhole you realize that it collapses behind you.")]
    [InlineData("Во время прохождения через червоточину вы заметили, что она коллапсировала за вами.")]
    public void AWormholeClosingBehindTheShipIsNoticed(string body)
    {
        var ev = CombatParser.Parse(Line("notify", body), Pilot);

        Assert.NotNull(ev);
        Assert.Equal(EventKind.WormholeCollapsed, ev!.Kind);
    }

    [Theory]
    [InlineData("Разорвано соединение между вашим компьютером и сервером EVE Online. <br>Причиной могли стать неполадки с сетевым подключением, перезагрузка сервера или временное нарушение в работе сети на одном из участков между вами и сервером EVE Online. <br> Советы по устранению неполадок можно прочесть <a href=\"https://support.eveonline.com/hc/en-us/articles/5876820591772-Network-issues\">здесь</a>.")]
    [InlineData("Соединение с сервером было прервано.")]
    public void ARussianClientLosingTheServerIsADisconnect(string body)
    {
        // Both Russian forms, the long one with its markup exactly as written.
        // Until now only the two English phrases counted, so a Russian client
        // never wrote a disconnect into the feed.
        var ev = CombatParser.Parse(Line("info", body), Pilot);

        Assert.NotNull(ev);
        Assert.Equal(EventKind.Disconnect, ev!.Kind);
    }

    [Fact]
    public void AConfigFromBeforeTheseKindsGetsTheirRulesOnLoad()
    {
        using var dir = new TempFolder("octo-alerts");
        var path = dir.File("config.json");

        // A file written by a build that knew six kinds. The player's own
        // settings on those six must survive; the three new rules must appear.
        System.IO.File.WriteAllText(path, """
            {
              "Alerts": [
                { "Kind": "TackleOnUs", "Enabled": false, "CooldownMs": 9000 },
                { "Kind": "DamageIn", "MinAmount": 250 }
              ]
            }
            """);

        var config = AppConfig.Load(path);

        // The old single tackle rule became the scram rule; its settings are the player's and stay.
        var tackle = Assert.Single(config.Alerts, r => r.Kind == "TackleScram");
        Assert.False(tackle.Enabled);
        Assert.Equal(9000, tackle.CooldownMs);

        // The old damage rule lives on as the PvE one, settings intact.
        Assert.Equal(250, Assert.Single(config.Alerts, r => r.Kind == "DamageInPve").MinAmount);

        Assert.Contains(config.Alerts, r => r.Kind == "HoldFull");
        Assert.Contains(config.Alerts, r => r.Kind == "Depleted");
        Assert.Contains(config.Alerts, r => r.Kind == "WormholeCollapsed");

        // Added once, not once per load.
        Assert.Equal(AppConfig.DefaultAlerts().Count, config.Alerts.Count);
    }
}
