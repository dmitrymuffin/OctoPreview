using System;
using System.Collections.Generic;
using System.Windows.Threading;
using OctoPreview.Logs;

namespace OctoPreview.Alerts;

/// <summary>
/// Plays rules on the live pilots so a look can be judged without waiting for
/// a fight: made-up events, handed to the same place a parsed log line goes.
/// Nothing is sent anywhere; the log is not touched.
/// </summary>
public sealed class DemoStand
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(400);

    /// <summary>Six seconds' worth of steps.</summary>
    private const int Steps = 15;

    private readonly Func<IReadOnlyList<string>> _pilots;
    private readonly Action<LogEvent, DateTime> _feed;
    private DispatcherTimer? _timer;

    /// <param name="pilots">Who is in a client right now; asked each time a demo starts.</param>
    /// <param name="feed">Where an event goes: the stats and the engine, exactly as a log line would.</param>
    public DemoStand(Func<IReadOnlyList<string>> pilots, Action<LogEvent, DateTime> feed)
    {
        _pilots = pilots;
        _feed = feed;
    }

    /// <summary>
    /// Plays the given rules on every live pilot: an event every 400 ms for
    /// six seconds. A demo already running is replaced.
    /// </summary>
    public void Play(params string[] kinds)
    {
        Stop();

        var pilots = _pilots();
        Diagnostics.DevLog.Note("ui", $"demo stand: {pilots.Count} pilot(s)");
        if (pilots.Count == 0) return;

        var random = new Random();
        var ticks = 0;

        void Once()
        {
            var now = DateTime.UtcNow;
            foreach (var pilot in pilots)
            foreach (var kind in kinds)
            {
                if (Event(kind, pilot, random) is { } ev) _feed(ev, now);
            }
        }

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Step };
        _timer.Tick += (_, _) =>
        {
            if (++ticks > Steps) { Stop(); return; }
            Once();
        };
        Once();
        _timer.Start();
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    /// <summary>One made-up event of a rule's kind, as the parser would have produced it.</summary>
    internal static LogEvent? Event(string kind, string pilot, Random random)
    {
        LogEvent Make(EventKind k, int amount = 0, string? actor = null, string? module = null, bool player = false) => new()
        {
            Timestamp = DateTime.UtcNow, Character = pilot, Kind = k, Text = "demo",
            Amount = amount, Actor = actor, Module = module, FromPlayer = player,
        };

        bool Is(string name) => string.Equals(kind, name, StringComparison.OrdinalIgnoreCase);

        if (Is(AlertEngine.DamageInPvp))
            return Make(EventKind.DamageIn, random.Next(250, 600), "Demo Pilot[DEMO](Loki)", "Heavy Pulse Laser II", player: true);
        if (Is(AlertEngine.DamageInPve))
            return Make(EventKind.DamageIn, random.Next(120, 400), "Sleepless Sentinel", "Sleeper Turret");
        if (Is("Heal"))
            return Make(EventKind.RemoteRepairReceived, random.Next(300, 550), "Demo Logi", "Large Remote Armor Repairer II");
        if (Is(AlertEngine.TackleScram))
            return Make(EventKind.TackleOnUs, 0, "Demo Pilot[DEMO](Sabre)", "Scrambler");
        if (Is(AlertEngine.TacklePoint))
            return Make(EventKind.TackleOnUs, 0, "Demo Pilot[DEMO](Lachesis)", "Disruptor");

        // A made-up gate jump, so the current-system label can be seen without
        // waiting for a real one. The system rides in Actor, exactly as the
        // parser puts it there for a real Jump.
        if (Is("system"))
        {
            var systems = new[] { "Amamake", "Rancer", "Tama", "J900202", "Jita" };
            return Make(EventKind.Jump, 0, systems[random.Next(systems.Length)]);
        }

        if (!Enum.TryParse<EventKind>(kind, true, out var parsed)) return null;

        return parsed switch
        {
            EventKind.TackleOnUs => Make(parsed, 0, "Demo Pilot[DEMO](Sabre)", "Scrambler"),
            EventKind.Decloak    => Make(parsed, 0, "Wormhole K162"),
            EventKind.CapDrainedFromUs => Make(parsed, random.Next(20, 60), "Demo Pilot[DEMO](Curse)", "Medium Energy Neutralizer II", player: true),
            _ => Make(parsed, 0, "demo"),
        };
    }
}
