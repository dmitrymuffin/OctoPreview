using System;
using System.Windows.Threading;
using OctoPreview.Logs;

namespace OctoPreview.Alerts;

/// <summary>
/// Feeds made-up damage and repair into the live meter, so its curves can be
/// watched and tuned without a real fight. It goes in by the same door a real log
/// line does - <see cref="LiveStats.Note"/> - so what is seen is exactly how the
/// meter will read a real one: the smoothing, the models, the balance, all of it.
///
/// Nothing is sent anywhere and no log is touched. It injects on the UI thread,
/// once every fifth of a second, at whatever rate the dials say, shaped three
/// ways: steady holds the number, ramp climbs to it over ten seconds (to watch
/// the meter chase a rising DPS), and random jitters around it (to watch the
/// smoothing damp the noise).
/// </summary>
public sealed class MeterFeeder
{
    public enum Shape { Steady, Ramp, Random }

    private const double StepSeconds = 0.2;

    /// <summary>How long it runs before stopping by itself: made-up numbers must not be left on a real client by a forgotten button.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly LiveStats _stats;
    private readonly DispatcherTimer _timer;
    private readonly Random _random = new();
    private DateTime _startedAt;

    /// <summary>The pilot to feed - one with a tile or a line, or there is nothing to watch.</summary>
    public string Character { get; set; } = "";

    /// <summary>The damage and the repair to aim for, per second.</summary>
    public int Dps { get; set; } = 800;
    public int Repair { get; set; } = 400;

    /// <summary>Capacitor neutralised from the pilot and coming in down a chain, GJ per second.</summary>
    public int Neut { get; set; } = 0;
    public int Cap { get; set; } = 0;

    public Shape Mode { get; set; } = Shape.Steady;

    public MeterFeeder(LiveStats stats)
    {
        _stats = stats;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(StepSeconds),
        };
        _timer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            if (now - _startedAt > Limit) { Stop(); return; }
            Feed(now);
        };
    }

    public bool Running => _timer.IsEnabled;

    /// <summary>Raised when it starts and when it stops, by hand or by its own limit.</summary>
    public event Action? RunningChanged;

    public void Start()
    {
        Diagnostics.DevLog.Note("ui", $"meter test feed: {Character}, {Dps}/{Repair}, {Mode}");
        _startedAt = DateTime.UtcNow;
        _timer.Start();
        RunningChanged?.Invoke();
    }

    public void Stop()
    {
        if (!_timer.IsEnabled) return;
        _timer.Stop();
        RunningChanged?.Invoke();
    }

    /// <summary>One step's worth of damage and repair, as two log events would bring it.</summary>
    internal void Feed(DateTime now)
    {
        if (Character.Length == 0) return;

        var elapsed = (now - _startedAt).TotalSeconds;
        Inject(RateFor(Dps, elapsed), EventKind.DamageIn, now);
        Inject(RateFor(Repair, elapsed), EventKind.RemoteRepairReceived, now);
        Inject(RateFor(Neut, elapsed), EventKind.CapDrainedFromUs, now);
        Inject(RateFor(Cap, elapsed), EventKind.CapTransferReceived, now);
    }

    private double RateFor(int target, double elapsed) => Mode switch
    {
        Shape.Ramp   => target * Math.Clamp(elapsed / 10.0, 0, 1),      // 0 -> target over ten seconds, then hold
        Shape.Random => target * (0.4 + _random.NextDouble() * 1.2),    // 40-160% of target, new each step
        _            => target,
    };

    private void Inject(double perSecond, EventKind kind, DateTime now)
    {
        var amount = (int)Math.Round(perSecond * StepSeconds);
        if (amount <= 0) return;

        _stats.Note(new LogEvent
        {
            Timestamp = now,
            Character = Character,
            Text = "",
            Kind = kind,
            Amount = amount,
            FromPlayer = false,
        }, now);
    }
}
