using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using OctoPreview.ClientSettings;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.ClientSettings;

/// <summary>
/// "Close all clients and lay out windows": the layout is laid out once, after
/// the last client has gone, whether or not the standing order is switched on.
/// </summary>
public sealed class AfterCloseTests
{
    [Fact]
    public void AskedOnceTheLayoutWaitsForTheLastClientAndIsLaidOutEvenWithTheOrderOff()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk();
            desk.Put("core_char_1.dat", Stream.Character("reference", "windows"));
            desk.Put("core_char_2.dat", Stream.Character("drifted"));
            desk.Put("core_char_3.dat", Stream.Character("drifted too"));

            var config = new AppConfig();
            var rule = new LayoutSyncRule();
            config.ClientSettings.Sets.Add(rule);
            rule.Enabled = false;                                   // the order is off: asked by hand anyway
            rule.SourceProfile = rule.TargetProfile = desk.Found().Key;
            rule.Reference = "1";
            rule.Receivers = new() { "2", "3" };

            var windows = 2;
            var said = "";
            var done = false;
            var after = new AfterClose(config, Dispatcher.CurrentDispatcher, () => windows, () => { })
            {
                Root = desk.Root,
                Backups = desk.Backups,
                Delay = TimeSpan.FromMilliseconds(200),
                ProcessCount = () => 0,
            };
            after.Said += (_, text, good) => { said = text; done = good; };

            after.LayOutOnceAllClosed();
            Pump(TimeSpan.FromMilliseconds(700));

            // Two clients still up: nothing written yet.
            Assert.False(done);
            Assert.NotEqual(File.ReadAllBytes(Path.Combine(desk.Profile, "core_char_1.dat")),
                            File.ReadAllBytes(Path.Combine(desk.Profile, "core_char_2.dat")));

            // The last one goes.
            windows = 0;
            after.ClientClosed();
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!done && DateTime.UtcNow < until) Pump(TimeSpan.FromMilliseconds(100));

            Assert.True(done, said);
            var reference = File.ReadAllBytes(Path.Combine(desk.Profile, "core_char_1.dat"));
            Assert.Equal(reference, File.ReadAllBytes(Path.Combine(desk.Profile, "core_char_2.dat")));
            Assert.Equal(reference, File.ReadAllBytes(Path.Combine(desk.Profile, "core_char_3.dat")));
            Assert.False(rule.Enabled);                              // asking once switches nothing on
        });
    }

    [Fact]
    public void TheOrderWaitsWhileATransferItContradictsIsBeingChosen()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk();
            desk.Put("core_char_1.dat", Stream.Character("reference", "windows"));
            desk.Put("core_char_2.dat", Stream.Character("set up by hand"));
            var mine = File.ReadAllBytes(Path.Combine(desk.Profile, "core_char_2.dat"));

            var config = new AppConfig();
            var rule = new LayoutSyncRule();
            config.ClientSettings.Sets.Add(rule);
            rule.Enabled = true;
            rule.SourceProfile = rule.TargetProfile = desk.Found().Key;
            rule.Reference = "1";
            rule.Receivers = new() { "2" };

            var held = true;
            var done = false;
            var after = new AfterClose(config, Dispatcher.CurrentDispatcher, () => 0, () => { })
            {
                Root = desk.Root,
                Backups = desk.Backups,
                Delay = TimeSpan.FromMilliseconds(100),
                ProcessCount = () => 0,
                Held = () => held,
            };
            after.Said += (_, _, good) => done = good;

            after.ClientClosed();
            Pump(TimeSpan.FromMilliseconds(800));
            Assert.False(done);
            Assert.Equal(mine, File.ReadAllBytes(Path.Combine(desk.Profile, "core_char_2.dat")));

            // The page is left with nothing carried over: the order does its work after all.
            held = false;
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!done && DateTime.UtcNow < until) Pump(TimeSpan.FromMilliseconds(100));
            Assert.True(done);
            Assert.NotEqual(mine, File.ReadAllBytes(Path.Combine(desk.Profile, "core_char_2.dat")));
        });
    }

    [Fact]
    public void EverySetIsLaidOutFromItsOwnSourceAndOneMessageTellsOfAll()
    {
        Sta.Run(() =>
        {
            using var desk = new Desk();
            foreach (var (id, words) in new[] { (1, "one"), (2, "x"), (3, "y"), (11, "eleven"), (12, "z"), (21, "w"), (22, "v") })
                desk.Put($"core_char_{id}.dat", Stream.Character(words));
            byte[] Of(int id) => File.ReadAllBytes(Path.Combine(desk.Profile, $"core_char_{id}.dat"));
            var (first, second, third) = (Of(1), Of(11), Of(22));

            var config = new AppConfig();
            var key = desk.Found().Key;
            var sets = config.ClientSettings.Sets;
            sets.Add(new() { Name = "A", Enabled = true, SourceProfile = key, TargetProfile = key, Reference = "1", Receivers = new() { "2", "3" }, Own = new() { "3" } });
            sets.Add(new() { Name = "B", Enabled = true, SourceProfile = key, TargetProfile = key, Reference = "11", Receivers = new() { "12" } });
            sets.Add(new() { Name = "C", Enabled = false, SourceProfile = key, TargetProfile = key, Reference = "21", Receivers = new() { "22" } });

            var told = new System.Collections.Generic.List<string>();
            var after = new AfterClose(config, Dispatcher.CurrentDispatcher, () => 0, () => { })
            {
                Root = desk.Root, Backups = desk.Backups, Delay = TimeSpan.FromMilliseconds(100), ProcessCount = () => 0,
            };
            after.Said += (_, text, _) => told.Add(text);
            var own = Of(3);
            after.ClientClosed();
            var until = DateTime.UtcNow.AddSeconds(5);
            while (told.Count == 0 && DateTime.UtcNow < until) Pump(TimeSpan.FromMilliseconds(100));

            Assert.Equal(first, Of(2));
            Assert.Equal(own, Of(3));                                   // keeps its own
            Assert.Equal(second, Of(12));
            Assert.Equal(third, Of(22));                                // that set is by hand
            var text = Assert.Single(told);
            Assert.Contains("A: ", text);
            Assert.Contains("B: ", text);
            Assert.NotEqual("", sets[0].LastRun);
            Assert.Equal("", sets[2].LastRun);
        });
    }

    private static void Pump(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = time };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
