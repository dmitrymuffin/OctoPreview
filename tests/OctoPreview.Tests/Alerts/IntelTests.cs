using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Alerts;
using OctoPreview.Config;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Alerts;

/// <summary>
/// "System named in intel", owner 15.12, for nullsec: the player picks the
/// channel and types the systems; somebody writing one of them there is a
/// notification like any other. One message is one sound, however many
/// clients have the channel open.
/// </summary>
public sealed class IntelTests
{
    private static readonly DateTime T0 = new(2026, 12, 15, 20, 0, 0, DateTimeKind.Utc);
    private const string Channel = "Fake Intel";

    private static AlertRule Rule(params string[] systems) => new()
    {
        Kind = IntelWatch.Rule, Sound = false, CooldownMs = 10000,
        Channels = new List<string> { Channel }, Systems = systems.ToList(),
        Look = AppConfig.Unseen(5000),
    };

    private static ChatLogWatcher.ChannelSaid Said(string text, string listener = "Fake Pilot 23", string sender = "Fake Pilot 31",
                                                   int second = 0, string channel = Channel) =>
        new(channel, listener, T0.AddSeconds(second), sender, text);

    // ---- the words ---------------------------------------------------------------

    [Theory]
    [InlineData("RO-0PZ", "RO-0PZ")]
    [InlineData("ro-0pz  Fake Pilot 40 nv", "RO-0PZ")]            // any case
    [InlineData("Fake Pilot 40  1ACJ-6", "1ACJ-6")]              // anywhere in the line
    [InlineData("RO-0PZ, +5", "RO-0PZ")]
    [InlineData("RO-0PZ* gate camp", "RO-0PZ")]
    [InlineData("status RO-0PZ?", "RO-0PZ")]
    [InlineData("RO-0PZX", null)]                                 // a whole word, not the start of one
    [InlineData("XRO-0PZ", null)]
    [InlineData("ro0pz nv", null)]                                // exact means exact
    [InlineData("F9-FUV  Fake Pilot 40", null)]                   // not on the list
    [InlineData("", null)]
    public void ASystemIsNamedAsAWholeWordInAnyCase(string message, string? system) =>
        Assert.Equal(system, IntelMatch.SystemIn(message, new[] { "RO-0PZ", "1ACJ-6" }, near: false));

    [Theory]
    [InlineData("ro0pz nv", "RO-0PZ", "ro0pz")]                   // the hyphen left out
    [InlineData("red in RO 0PZ", "RO-0PZ", "RO 0PZ")]             // or typed as a space
    [InlineData("RO-OPZ +3", "RO-0PZ", "RO-OPZ")]                 // O for 0
    [InlineData("IACJ-6 gate", "1ACJ-6", "IACJ-6")]               // I for 1
    [InlineData("lacj6", "1ACJ-6", "lacj6")]                      // l for 1, and no hyphen
    [InlineData("RO-0PX nv", "RO-0PZ", "RO-0PX")]                 // one wrong sign
    [InlineData("RO-0P nv", "RO-0PZ", "RO-0P")]                   // one missing
    [InlineData("RO-0PZZ nv", "RO-0PZ", "RO-0PZZ")]               // one extra
    [InlineData("R0-OPZ nv", "RO-0PZ", "R0-OPZ")]
    [InlineData("OR-0PZ nv", "RO-0PZ", "OR-0PZ")]                 // two neighbours swapped
    [InlineData("RO-0PZ nv", "RO-0PZ", "RO-0PZ")]
    public void ANearSpellingIsTheSystemToo(string message, string system, string written)
    {
        var found = IntelMatch.Find(message, new[] { "RO-0PZ", "1ACJ-6" });
        Assert.Equal((system, written), found);
    }

    [Theory]
    [InlineData("RO-0XX nv")]                                     // two slips
    [InlineData("R-0P nv")]                                       // two missing
    [InlineData("F9-FUV  Fake Pilot 40")]
    [InlineData("0PZ RO")]                                        // the halves the other way round
    [InlineData("ok ro zero pz")]
    public void TwoSlipsAreAnotherName(string message) =>
        Assert.Null(IntelMatch.SystemIn(message, new[] { "RO-0PZ", "1ACJ-6" }));

    [Fact]
    public void TheExactNameWinsOverANearOneAndAShortNameForgivesNoSlip()
    {
        // Two listed neighbours one sign apart: each is itself, wherever it stands in the line.
        Assert.Equal("RO-0PX", IntelMatch.SystemIn("RO-0PX nv", new[] { "RO-0PZ", "RO-0PX" }));
        Assert.Equal("RO-0PX", IntelMatch.SystemIn("was RO-0PY now RO-0PX", new[] { "RO-0PZ", "RO-0PX" }));

        // Four signs: a single one is a quarter of the name.
        Assert.Null(IntelMatch.SystemIn("Jit is busy", new[] { "Jita" }));
        Assert.Null(IntelMatch.SystemIn("Rita is busy", new[] { "Jita" }));
        Assert.Equal("Jita", IntelMatch.SystemIn("jita is busy", new[] { "Jita" }));

        // The list itself may be typed without the hyphen.
        Assert.Equal("RO0PZ", IntelMatch.SystemIn("RO-0PZ* Fake Pilot 40", new[] { "RO0PZ" }));
    }

    [Fact]
    public void TheListIsTypedAnyWayAndKeptUpperCaseEachOnce()
    {
        Assert.Equal(new[] { "RO-0PZ", "1ACJ-6", "BNX-AS" }, IntelMatch.Parse("ro-0pz, 1ACJ-6\r\nbnx-as  RO-0PZ;"));
        Assert.Equal("RO-0PZ 1ACJ-6", IntelMatch.Show(new[] { "RO-0PZ", "1ACJ-6" }));
        Assert.Empty(IntelMatch.Parse("  , "));
        Assert.Null(IntelMatch.SystemIn("RO-0PZ", Array.Empty<string>()));
    }

    [Theory]
    [InlineData("RO-0PZ clr", true)]
    [InlineData("RO-0PZ CLEAR", true)]
    [InlineData("clr RO-0PZ", true)]
    [InlineData("RO-0PZ Clearly a trap", false)]
    [InlineData("RO-0PZ nv", false)]
    public void ClearIsAWordOfItsOwn(string message, bool clear) =>
        Assert.Equal(clear, IntelMatch.SaysClear(message));

    // ---- one line, one event -----------------------------------------------------

    [Fact]
    public void ALineNamingAListedSystemIsAnEvent()
    {
        var ev = new IntelWatch().Hear(Said("RO-0PZ  Fake Pilot 40 nv"), Rule("RO-0PZ"), T0);

        Assert.NotNull(ev);
        Assert.Equal(EventKind.Intel, ev!.Kind);
        Assert.Equal("RO-0PZ", ev.Module);
        Assert.Equal("Fake Pilot 31", ev.Actor);
        Assert.Equal(Channel, ev.Channel);
        Assert.Equal("Fake Pilot 23", ev.Character);
        Assert.False(ev.Echo);
        Assert.Equal("RO-0PZ", AlertEngine.LabelFor(ev));
    }

    [Fact]
    public void AnotherChannelOrAnotherSystemIsNothing()
    {
        var watch = new IntelWatch();
        Assert.Null(watch.Hear(Said("RO-0PZ", channel: "Fake Corp"), Rule("RO-0PZ"), T0));
        Assert.Null(watch.Hear(Said("F9-FUV red"), Rule("RO-0PZ"), T0));
        Assert.Equal("", watch.Dropped);
    }

    [Fact]
    public void ANearSpellingFiresUnderTheListedNameUnlessTheRuleWantsItExact()
    {
        var watch = new IntelWatch();
        var ev = watch.Hear(Said("ro0px  Fake Pilot 40"), Rule("RO-0PZ"), T0);

        Assert.Equal("RO-0PZ", ev!.Module);                       // the pause and the feed go by the listed name
        Assert.Equal("ro0px", watch.Written);

        var exact = Rule("RO-0PZ");
        exact.NearSpelling = false;
        Assert.Null(watch.Hear(Said("ro0px  Fake Pilot 40", second: 5), exact, T0));
        Assert.NotNull(watch.Hear(Said("RO-0PZ  Fake Pilot 40", second: 6), exact, T0));
        Assert.Equal("", watch.Written);
    }

    [Fact]
    public void ClearIsLeftAloneUnlessTheRuleSaysOtherwise()
    {
        var watch = new IntelWatch();
        Assert.Null(watch.Hear(Said("RO-0PZ clr"), Rule("RO-0PZ"), T0));
        Assert.Equal("RO-0PZ said clear", watch.Dropped);

        var rule = Rule("RO-0PZ");
        rule.IgnoreClear = false;
        Assert.NotNull(watch.Hear(Said("RO-0PZ clr"), rule, T0));
    }

    [Fact]
    public void EveryClientsCopyOfTheLineAfterTheFirstIsAnEcho()
    {
        var watch = new IntelWatch();
        var rule = Rule("RO-0PZ");

        var first = watch.Hear(Said("RO-0PZ nv", listener: "Fake Pilot 23"), rule, T0);
        var second = watch.Hear(Said("RO-0PZ nv", listener: "Fake Pilot 24"), rule, T0.AddSeconds(1));
        var third = watch.Hear(Said("RO-0PZ nv", listener: "Fake Pilot 25"), rule, T0.AddSeconds(1));

        Assert.False(first!.Echo);
        Assert.True(second!.Echo);
        Assert.True(third!.Echo);
        Assert.Equal("Fake Pilot 24", second.Character);          // its own pilot's preview

        // The same words a second later are another message.
        Assert.False(watch.Hear(Said("RO-0PZ nv", second: 1), rule, T0.AddSeconds(2))!.Echo);
    }

    /// <summary>16.12: clients stamp one message up to a second apart, and with no pause in the rule that was two notifications.</summary>
    [Fact]
    public void CopiesStampedASecondApartAreOneMessage()
    {
        var rule = Rule("RO-0PZ");
        rule.CooldownMs = 0;
        var (engine, raised) = Engine(rule);
        var watch = new IntelWatch();

        for (var i = 1; i <= 7; i++)
            engine.Handle(watch.Hear(Said("RO-0PZ nv", listener: "Fake Pilot " + i, second: i % 2), rule, T0.AddSeconds(i / 3))!);

        Assert.Single(raised);
    }

    /// <summary>The same words again, a second later, in every client: two messages whichever order the logs are read in.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSameWordsTwiceAreTwoMessagesInEveryClient(bool clientByClient)
    {
        var watch = new IntelWatch();
        var rule = Rule("RO-0PZ");
        var lines = from pilot in Enumerable.Range(1, 5) from second in new[] { 0, 1 } select (pilot, second);
        if (!clientByClient) lines = lines.OrderBy(l => l.second);

        Assert.Equal(2, lines.Count(l => !watch.Hear(Said("RO-0PZ nv", "Fake Pilot " + l.pilot, second: l.second), rule, T0)!.Echo));

        // A file read again from its top says nothing new.
        Assert.True(watch.Hear(Said("RO-0PZ nv", "Fake Pilot 1", second: 1), rule, T0)!.Echo);
    }

    [Fact]
    public void TheWatcherIsAskedForTheChannelsOnlyWhileTheRuleCanFire()
    {
        var rule = Rule("RO-0PZ");
        rule.Channels!.Add(Channel);                              // twice by hand
        Assert.Equal(new[] { Channel }, IntelWatch.ChannelsOf(new[] { rule }));

        rule.Enabled = false;
        Assert.Empty(IntelWatch.ChannelsOf(new[] { rule }));

        rule.Enabled = true;
        rule.Systems = new List<string>();
        Assert.Empty(IntelWatch.ChannelsOf(new[] { rule }));
    }

    // ---- through the rules ---------------------------------------------------------

    private static (AlertEngine Engine, List<Alert> Raised) Engine(AlertRule rule)
    {
        var engine = new AlertEngine(new AppConfig { Alerts = new List<AlertRule> { rule } }, previews: null);
        var raised = new List<Alert>();
        engine.Raised += raised.Add;
        return (engine, raised);
    }

    [Fact]
    public void OneMessageIsOneLineInTheFeedWhateverTheNumberOfClients()
    {
        var rule = Rule("RO-0PZ");
        var (engine, raised) = Engine(rule);
        var watch = new IntelWatch();

        foreach (var listener in new[] { "Fake Pilot 23", "Fake Pilot 24", "Fake Pilot 25" })
            engine.Handle(watch.Hear(Said("RO-0PZ  Fake Pilot 40 nv", listener), rule, T0)!);

        var alert = Assert.Single(raised);
        Assert.Equal(Channel, alert.Character);                   // the feed says where, not which client read it first
        Assert.Equal("RO-0PZ: Fake Pilot 31 > RO-0PZ  Fake Pilot 40 nv", alert.Message);
    }

    [Fact]
    public void TheSameSystemAgainIsTheSameNewsAndAnotherSystemIsNot()
    {
        var rule = Rule("RO-0PZ", "1ACJ-6");
        var (engine, raised) = Engine(rule);
        var watch = new IntelWatch();

        // Read off two different clients' logs: the cooldown is the system's, not the pilot's.
        engine.Handle(watch.Hear(Said("RO-0PZ nv", "Fake Pilot 23"), rule, T0)!);
        engine.Handle(watch.Hear(Said("RO-0PZ +2", "Fake Pilot 24", second: 2), rule, T0)!);
        engine.Handle(watch.Hear(Said("1ACJ-6 nv", "Fake Pilot 23", second: 3), rule, T0)!);

        Assert.Equal(new[] { "RO-0PZ", "1ACJ-6" }, raised.Select(a => a.Message.Split(':')[0]));
    }

    [Fact]
    public void OurOwnPilotsReportIsNotNewsToUs()
    {
        var rule = Rule("RO-0PZ");
        var (engine, raised) = Engine(rule);
        engine.IsOurs = name => name == "Fake Pilot 24";

        engine.Handle(new IntelWatch().Hear(Said("RO-0PZ nv", sender: "Fake Pilot 24"), rule, T0)!);

        Assert.Empty(raised);
    }

    [Fact]
    public void OurOwnPilotsReportCountsWhenThePlayerAsksForItAndOnceForAllClients()
    {
        var rule = Rule("RO-0PZ");
        rule.OwnPilots = true;
        rule.CooldownMs = 0;
        var (engine, raised) = Engine(rule);
        engine.IsOurs = name => name.StartsWith("Fake Pilot");
        var watch = new IntelWatch();

        for (var i = 1; i <= 7; i++)
            engine.Handle(watch.Hear(Said("RO-0PZ nv", listener: "Fake Pilot " + i, sender: "Fake Pilot 3"), rule, T0)!);

        Assert.Single(raised);
    }

    [Fact]
    public void TheClientInFrontHasNoSayInIt()
    {
        // "Silent on the active client" is every rule's default, and the
        // first copy may well come from the client in front.
        var rule = Rule("RO-0PZ");
        rule.ShowOnlyWhenUnfocused = true;
        var (engine, raised) = Engine(rule);
        engine.IsInFront = _ => true;

        engine.Handle(new IntelWatch().Hear(Said("RO-0PZ nv"), rule, T0)!);

        Assert.Single(raised);
    }

    [Fact]
    public void ARuleSwitchedOffHearsNothing()
    {
        var rule = Rule("RO-0PZ");
        rule.Enabled = false;
        var (engine, raised) = Engine(rule);

        engine.Handle(new IntelWatch().Hear(Said("RO-0PZ nv"), rule, T0)!);

        Assert.Empty(raised);
    }
}
