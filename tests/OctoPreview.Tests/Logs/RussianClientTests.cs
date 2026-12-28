using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// The same events, written by a client running in Russian.
///
/// Every line here is a real one, lifted whole out of two players' gamelogs -
/// 85 637 files between them, 35 560 of which were written by a Russian
/// client. The markup is kept exactly as EVE wrote it, because half of what
/// the parser has to cope with is the markup.
///
/// The direction of a combat event comes from the colour code and so was
/// already language-independent. Everything that came from an English word
/// was not, and three of those mattered: a tackle on us read as somebody
/// else's tackle, so the one alert this tool exists for never fired; the
/// amount of incoming damage read as zero, and the default rule ignores
/// damage below one, so damage alerts never fired either; and a repair
/// received read as a repair given.
/// </summary>
public sealed class RussianClientTests
{
    private const string Pilot = "Test Pilot";

    // ---- tackle ------------------------------------------------------------

    private const string TackleOnUs =
        "[ 2026.04.16 19:50:08 ] (combat) <color=0xffffffff><b>Попытка варп-глушения:</b> " +
        "<color=0x77ffffff><font size=10>источник</font> <color=0xffffffff><b><font size=12>" +
        "<color=0xFFFFFFFF><b><localized hint=\"Flycatcher\">Flycatcher*</b></color></font> " +
        "<font size=11>[Fake Pilot 41] -</font>,</b> <color=0x77ffffff><font size=10>цель " +
        "<b><color=0xffffffff></font>вы!";

    private const string TackleByUs =
        "[ 2026.04.16 19:51:09 ] (combat) <color=0xffffffff><b>Попытка варп-глушения:</b> " +
        "<color=0x77ffffff><font size=10>источник</font> <color=0xffffffff><b>вы,</b> " +
        "<color=0x77ffffff><font size=10>цель <b><color=0xffffffff></font><font size=12>" +
        "<color=0xFFFFFFFF><b><localized hint=\"Flycatcher\">Flycatcher*</b></color></font> " +
        "<font size=11>[Fake Pilot 41] -</font>";

    private const string TackleOther =
        "[ 2026.04.16 19:41:00 ] (combat) <color=0xffffffff><b>Попытка варп-подавления:</b> " +
        "<color=0x77ffffff><font size=10>источник</font> <color=0xffffffff><b><font size=12>" +
        "<color=0xFFFFFFFF><b><localized hint=\"Sleipnir\">Sleipnir*</b></color></font> " +
        "<font size=11>[Fake Pilot 42] -</font>,</b> <color=0x77ffffff><font size=10>цель " +
        "<b><color=0xffffffff></font><font size=12><color=0xFFFFFFFF><b>" +
        "<localized hint=\"Basilisk\">Basilisk*</b></color></font> <font size=11>[fake pilot 43] -</font>";

    [Fact]
    public void ATackleOnUsIsATackleOnUs()
    {
        var ev = CombatParser.Parse(TackleOnUs, Pilot);

        // The whole tool exists for this alert. In Russian it used to come out
        // as somebody else's tackle, which raises nothing.
        Assert.NotNull(ev);
        Assert.Equal(EventKind.TackleOnUs, ev!.Kind);
        Assert.Contains("Flycatcher", ev.Actor);
    }

    [Fact]
    public void ATackleWeAppliedIsOurs()
    {
        var ev = CombatParser.Parse(TackleByUs, Pilot);

        Assert.Equal(EventKind.TackleByUs, ev!.Kind);
        Assert.Contains("Flycatcher", ev.Actor);
    }

    [Fact]
    public void TackleBetweenTwoOtherPeopleStaysQuiet()
    {
        var ev = CombatParser.Parse(TackleOther, Pilot);

        // Grid noise. Raising on this is how a tool cries wolf in a fleet fight.
        Assert.Equal(EventKind.TackleOther, ev!.Kind);
    }

    [Fact]
    public void BothRussianWordsForTackleAreUnderstood()
    {
        // Scrambling is "варп-глушение" and disruption is "варп-подавление";
        // the corpus holds 5 498 of the first and 92 of the second.
        Assert.Equal(EventKind.TackleOnUs, CombatParser.Parse(TackleOnUs, Pilot)!.Kind);
        Assert.Equal(EventKind.TackleOther, CombatParser.Parse(TackleOther, Pilot)!.Kind);
    }

    // ---- damage ------------------------------------------------------------

    private const string DamageIn =
        "[ 2026.04.16 19:39:45 ] (combat) <color=0xffcc0000><b>262</b> <color=0x77ffffff>" +
        "<font size=10>из</font> <b><color=0xffffffff>Fake Pilot 35[FAK5](" +
        "<localized hint=\"Nighthawk\">Nighthawk*)</b><font size=10><color=0x77ffffff> - " +
        "<localized hint=\"Caldari Navy Scourge Heavy Missile\">Caldari Navy Scourge Heavy Missile*" +
        "</localized> - Попал";

    [Fact]
    public void IncomingDamageCarriesItsAmount()
    {
        var ev = CombatParser.Parse(DamageIn, Pilot);

        Assert.Equal(EventKind.DamageIn, ev!.Kind);

        // Zero here is not a cosmetic loss: the damage rule ships with "ignore
        // anything below 1", so an amount that fails to parse silences the
        // alert completely.
        Assert.Equal(262, ev.Amount);
        Assert.Contains("Fake Pilot 35", ev.Actor);
    }

    // ---- remote repair -----------------------------------------------------

    private const string RepairReceived =
        "[ 2026.08.13 09:17:41 ] (combat) <color=0xffccff66><b>447</b><color=0x77ffffff>" +
        "<font size=10> единиц запаса прочности брони получено дистанционным ремонтом от </font>" +
        "<b><color=0xffffffff><font size=12><color=0xFFFFFFFF><b>" +
        "<localized hint=\"Abaddon\">Abaddon*</b></color></font> <font size=11>[Fake Pilot 44] -</font></b>" +
        "<color=0x77ffffff><font size=10> - <localized hint=\"Large I-ax Enduring Remote Armor Repairer\">" +
        "Large I-ax Enduring Remote Armor Repairer*</font>";

    [Fact]
    public void ARepairReceivedIsReceivedAndNotGiven()
    {
        var ev = CombatParser.Parse(RepairReceived, Pilot);

        // "получено ... от" is somebody repairing us. It used to come out as
        // us repairing somebody, which is the opposite fact about the fight.
        Assert.Equal(EventKind.RemoteRepairReceived, ev!.Kind);
        Assert.Equal(447, ev.Amount);
        Assert.Contains("Abaddon", ev.Actor);
    }

    // ---- capacitor ---------------------------------------------------------

    private const string CapTaken =
        "[ 2026.08.21 14:42:22 ] (combat) <color=0xff7fffff><b>+0 ГДж</b><color=0x77ffffff>" +
        "<font size=10> энергии извлечено из </font><b><color=0xffffffff>" +
        "<localized hint=\"Emergent Watchman\">Emergent Watchman*</b><color=0x77ffffff><font size=10> - " +
        "<localized hint=\"Medium Abyssal Energy Nosferatu\">Medium Abyssal Energy Nosferatu*</font>";

    private const string CapGiven =
        "[ 2026.09.07 11:59:30 ] (combat) <color=0xffe57f7f><b>-25 ГДж</b><color=0x77ffffff>" +
        "<font size=10> энергии извлечено и передано </font><b><color=0xffffffff><font size=12>" +
        "<color=0xFFFFFFFF><b><localized hint=\"Prophecy\">Prophecy*</b></color></font> " +
        "<font size=11>[Fake Pilot 45] -</font></b><color=0x77ffffff><font size=10> - " +
        "<localized hint=\"Medium Ghoul Compact Energy Nosferatu\">Medium Ghoul Compact Energy Nosferatu*</font>";

    [Fact]
    public void CapacitorWarfareKeepsItsDirectionAndItsAmount()
    {
        // Direction already came from the colour and was never in doubt; the
        // amount came from the English word "GJ" and was.
        Assert.Equal(EventKind.CapDrainedByUs, CombatParser.Parse(CapTaken, Pilot)!.Kind);

        var drained = CombatParser.Parse(CapGiven, Pilot);
        Assert.Equal(EventKind.CapDrainedFromUs, drained!.Kind);
        Assert.Equal(25, drained.Amount);
        Assert.Contains("Prophecy", drained.Actor);
    }

    // ---- notify and navigation ---------------------------------------------

    private const string Decloak =
        "[ 2026.04.06 12:50:55 ] (notify) Маскировка выключается: вы подлетели к объекту " +
        "<localized hint=\"Astrahus\">Astrahus*.";

    private const string Jump =
        "[ 2026.04.16 20:04:36 ] (None) Осуществляется прыжок из " +
        "<localized hint=\"Saisio\">Saisio* в <localized hint=\"Nomaa\">Nomaa*";

    private const string Undock =
        "[ 2026.05.14 00:33:36 ] (None) Выход из дока " +
        "<localized hint=\"Amarr VIII (Oris) - Emperor Family Academy\">" +
        "Amarr VIII (Oris) - Академия Emperor Family* в звездную систему " +
        "<localized hint=\"Amarr\">Amarr*.";

    [Fact]
    public void LosingTheCloakIsNoticed()
    {
        var ev = CombatParser.Parse(Decloak, Pilot);

        Assert.Equal(EventKind.Decloak, ev!.Kind);
        Assert.Contains("Astrahus", ev.Actor);
    }

    [Fact]
    public void JumpingAndUndockingAreNoticed()
    {
        var jump = CombatParser.Parse(Jump, Pilot);
        Assert.Equal(EventKind.Jump, jump!.Kind);
        Assert.Contains("Nomaa", jump.Actor);

        var undock = CombatParser.Parse(Undock, Pilot);
        Assert.Equal(EventKind.Undock, undock!.Kind);
        Assert.Contains("Amarr", undock.Actor);
    }

    // ---- the header --------------------------------------------------------

    [Fact]
    public void TheRussianListenerLineNamesThePilot()
    {
        // Already handled, and worth a test so it stays that way: without it
        // every line in the file is filed under nobody.
        Assert.Equal("Фейк Пилот 14",
            OctoPreview.Clients.WindowEnumerator.ParseCharacter("EVE - Фейк Пилот 14"));
    }
}
