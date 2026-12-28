using System;
using System.Collections.Generic;
using System.Linq;
using System.Media;
using System.Windows.Media;
using OctoPreview.Config;
using OctoPreview.Logs;
using OctoPreview.Preview;

namespace OctoPreview.Alerts;

/// <summary>What the player should be told, and how loudly.</summary>
public sealed record Alert(DateTime When, string Character, EventKind Kind, string Message, Color Colour);

/// <summary>
/// Turns parsed log events into notifications.
///
/// THE ONE RULE THIS CLASS ENFORCES: it can play a sound, outline a preview and
/// append a line to the feed. That is the complete list. It holds no reference to
/// anything that can send input to the game, and it must never be given one -
/// "log says tackled, so the tool reacts" is precisely the automation CCP bans.
/// The player sees the alert and decides what to do.
/// </summary>
public sealed class AlertEngine
{
    private readonly AppConfig _config;
    private readonly PreviewManager? _previews;
    private readonly Dictionary<(string Character, string Rule), DateTime> _lastFired = new();

    /// <summary>
    /// Raised for every alert that survives the rules, on whichever thread called
    /// <see cref="Handle"/> - the host marshals log events to the UI thread before
    /// they get here, because the rules, the tracker and the previews all live on it.
    /// </summary>
    public event Action<Alert>? Raised;

    /// <summary>
    /// Whether that pilot's client is the window in front right now. Supplied by
    /// the host, because knowing it needs the tracker and the foreground window,
    /// and this class is deliberately kept away from anything larger than a rule.
    /// </summary>
    public Func<string, bool>? IsInFront { get; set; }

    public AlertEngine(AppConfig config, PreviewManager? previews)
    {
        _config = config;
        _previews = previews;
    }

    private static readonly Dictionary<EventKind, Color> Colours = new()
    {
        [EventKind.TackleOnUs]       = Color.FromRgb(255, 70, 70),
        [EventKind.DamageIn]         = IncomingColours.Pve,
        [EventKind.Decloak]          = Color.FromRgb(120, 200, 255),
        [EventKind.Jammed]           = Color.FromRgb(200, 120, 255),
        [EventKind.CapDrainedFromUs] = Color.FromRgb(255, 220, 90),
        [EventKind.TargetLocksBroken]= Color.FromRgb(200, 120, 255),

        // Our jam: good news, in a cool teal - the violet of being jammed is
        // the bad news, and the two must not be told apart by the word alone.
        [EventKind.JamByUs]          = Color.FromRgb(70, 215, 200),
        [EventKind.Disconnect]       = Color.FromRgb(255, 60, 60),
        [EventKind.RemoteRepairReceived] = IncomingColours.Heal,
        [EventKind.CapTransferReceived] = IncomingColours.CapIn,
        [EventKind.HoldFull]         = Color.FromRgb(120, 220, 140),
        [EventKind.Depleted]         = Color.FromRgb(180, 180, 120),
        [EventKind.WormholeCollapsed]= Color.FromRgb(120, 160, 255),

        // Amber: something is not right with our own side, not an attack.
        [EventKind.NotShooting]      = Color.FromRgb(230, 170, 60),

        // Somebody next door: a hot orange of its own, neither the red of
        // being held nor the amber above.
        [EventKind.Intel]            = Color.FromRgb(255, 140, 50),
    };

    /// <summary>Damage from a capsuleer: blood red, not the orange of the rats.</summary>
    private static readonly Color PvpColour = IncomingColours.Pvp;

    /// <summary>
    /// Plays a rule's sound on demand - the "test" button. The same call the
    /// alert makes, so what the player hears now is what they will hear then.
    /// </summary>
    public static void Preview(AlertRule rule, int master = 100)
    {
        var pvp = string.Equals(rule.Kind, DamageInPvp, StringComparison.OrdinalIgnoreCase);
        var kind = KindOf(rule.Kind);
        PlaySound(kind, rule, master, pvp);
    }

    /// <summary>The event kind behind a rule name - the two damage rules and the two tackle rules share theirs.</summary>
    public static EventKind KindOf(string rule)
    {
        if (string.Equals(rule, DamageInPvp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(rule, DamageInPve, StringComparison.OrdinalIgnoreCase)) return EventKind.DamageIn;
        if (string.Equals(rule, TackleScram, StringComparison.OrdinalIgnoreCase)
            || string.Equals(rule, TacklePoint, StringComparison.OrdinalIgnoreCase)) return EventKind.TackleOnUs;
        return Enum.TryParse<EventKind>(rule, true, out var k) ? k : EventKind.Unknown;
    }

    /// <summary>
    /// Which rule an event answers to. One kind of event, two rules, for
    /// incoming damage: rats and capsuleers are the same line in the log and
    /// not the same thing to the player - one is the sound of farming, the
    /// other is the alert. Everything else is its own kind.
    /// </summary>
    public static string RuleFor(LogEvent ev) => ev.Kind switch
    {
        EventKind.DamageIn => ev.FromPlayer ? DamageInPvp : DamageInPve,
        EventKind.TackleOnUs => ev.Module == "Disruptor" ? TacklePoint : TackleScram,
        _ => ev.Kind.ToString(),
    };

    public const string DamageInPve = "DamageInPve";
    public const string DamageInPvp = "DamageInPvp";

    /// <summary>
    /// Whether a rule is a flow - damage, repair - rather than a moment. A flow
    /// lights the tile like anything else but is not spelled out on it: the
    /// readings say it better, with a number.
    /// </summary>
    public static bool IsFlow(string rule) =>
        string.Equals(rule, DamageInPvp, StringComparison.OrdinalIgnoreCase)
        || string.Equals(rule, DamageInPve, StringComparison.OrdinalIgnoreCase)
        || string.Equals(rule, nameof(EventKind.RemoteRepairReceived), StringComparison.OrdinalIgnoreCase)
        || string.Equals(rule, nameof(EventKind.CapTransferReceived), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A scrambler and a disruptor are different lines in the log - "Warp
    /// scramble attempt" against "Warp disruption attempt" - and different
    /// things to a pilot: one kills the microwarpdrive, the other does not.
    /// Two rules, so each can have its own sound and its own look.
    /// </summary>
    public const string TackleScram = "TackleScram";
    public const string TacklePoint = "TacklePoint";

    /// <summary>
    /// A tackle is written once, when the module is switched on, and never
    /// again while it cycles - measured on the owner's own clients. So its
    /// notification cannot last "while it lasts": it burns for whatever its
    /// rule is set to and goes out.
    ///
    /// Keeping it alight from the fight was tried - every line of capsuleer
    /// damage on the same pilot renewed it - and taken out again. Being shot
    /// is not being held: a scram is taken off while the guns keep firing,
    /// and a light that says "still scrammed" because something hurts is a
    /// light that lies at the moment the pilot decides whether to warp.
    /// </summary>
    /// <summary>
    /// Which rule owns the tile when several are lit at once. Losing the
    /// server, being held, being shot by a capsuleer - in that order, and
    /// everything else under them. Two alerts at once are a fight, and the
    /// tile must say the thing that gets you killed first.
    /// </summary>
    /// <summary>
    /// Where "worth acting on" begins on the ladder below.
    ///
    /// Losing the server, being held, a capsuleer shooting you: those are the
    /// four a pilot drops what they are doing for. Reps, a jam, a full hold and
    /// the rest are worth knowing and not worth a red light - a lamp that is red
    /// for a full ore hold is a lamp nobody looks at twice.
    /// </summary>
    public const int AlarmRank = 80;

    /// <summary>Whether a rule is worth acting on rather than worth knowing.</summary>
    public static bool IsAlarm(string rule) => RankFor(rule) >= AlarmRank;

    public static int RankFor(string rule) => rule.ToLowerInvariant() switch
    {
        "disconnect" => 100,
        "tacklescram" => 90,
        "tacklepoint" => 85,
        "damageinpvp" => 80,
        "jammed" => 70,
        "targetlocksbroken" => 70,
        "intel" => 65,
        "capdrainedfromus" => 60,
        "decloak" => 50,
        "jambyus" => 35,
        "wormholecollapsed" => 40,
        "notshooting" => 32,
        "damageinpve" => 30,
        "remoterepairreceived" => 20,
        "captransferreceived" => 20,
        "holdfull" => 10,
        "depleted" => 10,
        _ => 0,
    };

    /// <summary>
    /// Whether a pilot named on a combat line is one of the player's own.
    /// Set by the host from the roster it tracks. Damage from your own alt -
    /// a smartbomb fleet splashing its neighbours while farming - is not an
    /// enemy on grid, and it must not sound like one: it lands on the same
    /// "from a capsuleer" branch a real gank does, so without this it rang the
    /// PvP alarm every cycle.
    /// </summary>
    public Func<string, bool>? IsOurs { get; set; }

    /// <summary>
    /// The pilot's name out of an actor as the client writes it: "Fake Pilot 37[FAKE2](Megathron)"
    /// on damage, "Nighthawk = Fake Pilot 39 [FAKE6] =" on capacitor warfare. Empty when
    /// there is no bracketed pilot to take it from - a rat.
    /// </summary>
    internal static string PilotNameOf(string? actor)
    {
        if (string.IsNullOrWhiteSpace(actor)) return "";

        var text = actor;
        var eq = text.IndexOf('=');
        if (eq >= 0) text = text[(eq + 1)..];          // "Ship = Pilot [CORP] =" -> " Pilot [CORP] ="

        var bracket = text.IndexOf('[');
        if (bracket < 0) return "";                     // a bare name is a rat
        return text[..bracket].Trim();
    }

    public void Handle(LogEvent ev)
    {
        // Friendly fire is not an alert. The log cannot tell a gank from your own
        // smartbomb splashing an alt, but the roster can.
        if (ev.Kind == EventKind.DamageIn && ev.FromPlayer &&
            IsOurs is { } ours && ours(PilotNameOf(ev.Actor)))
        {
            if (Diagnostics.DevLog.Enabled)
                Diagnostics.DevLog.Note("alert", $"{ev.Character} {ev.Kind} from {ev.Actor}: friendly, dropped");
            return;
        }

        var wanted = RuleFor(ev);
        var rule = _config.Alerts.FirstOrDefault(
            r => r.Enabled && string.Equals(r.Kind, wanted, StringComparison.OrdinalIgnoreCase));
        if (rule is null)
        {
            if (Diagnostics.DevLog.Enabled)
                Diagnostics.DevLog.Note("alert", $"{ev.Character} {ev.Kind} -> {wanted}: no enabled rule");
            return;
        }

        // Our own pilot's report in the intel channel is not news to us, unless
        // the player asked for those too.
        if (ev.Kind == EventKind.Intel && rule.OwnPilots != true && IsOurs is { } mine && mine(ev.Actor ?? ""))
        {
            if (Diagnostics.DevLog.Enabled)
                Diagnostics.DevLog.Note("alert", $"intel {ev.Module} in {ev.Channel} from {ev.Actor}: our own pilot, dropped");
            return;
        }

        if (rule.OnlyFromPlayers && !ev.FromPlayer)
        {
            if (Diagnostics.DevLog.Enabled)
                Diagnostics.DevLog.Note("alert", $"{ev.Character} {wanted} from {ev.Actor ?? "?"}: not a capsuleer, dropped");
            return;
        }

        if (rule.MinAmount > 0 && ev.Amount < rule.MinAmount)
        {
            if (Diagnostics.DevLog.Enabled)
                Diagnostics.DevLog.Note("alert", $"{ev.Character} {wanted} amount {ev.Amount} < min {rule.MinAmount}");
            return;
        }

        var colour = ColourFor(rule, ev);

        // Which client happens to be in front means nothing to a line of an
        // intel channel: it is the same line in every client's log, and which
        // copy came first is chance. So it is heard and shown regardless.
        var intel = ev.Kind == EventKind.Intel;
        var inFront = !intel && IsInFront?.Invoke(ev.Character) == true;

        // The tile hears every event, cooldown or not: a notification that
        // holds "while it lasts" lasts because the lines keep arriving, and
        // the cooldown is there to spare the ears and the feed, not the eyes.
        //
        // Unless the rule says not to show it on the window in front at all.
        var shows = Shows(rule, ev.Kind, inFront);
        if (Diagnostics.DevLog.Enabled)
            Diagnostics.DevLog.Note("alert",
                $"{ev.Character} {wanted} from {ev.Actor ?? "-"} amount={ev.Amount} inFront={inFront} shows={shows} " +
                $"look(fill={rule.Look.Fill} word={rule.Look.Overlay} row={rule.Look.Row})");
        // A look with neither wash nor word paints nothing, and is not handed
        // to the preview at all: lit, it would still put the picture away.
        if (shows && (rule.Look.Fill || rule.Look.Overlay || !intel))
            _previews?.Notify(ev.Character, wanted, rule.Look, colour, IsFlow(wanted) ? "" : LabelFor(ev), RankFor(wanted));

        // Another client's copy of a line already announced: its preview has
        // been painted, and that is all a copy does.
        if (ev.Echo) return;

        // Damage arrives one line per weapon per cycle - without a cooldown a single
        // gank produces dozens of identical alerts and the player learns to ignore them.
        // An intel report is one per system, not per pilot: the same system
        // named again a few seconds later is the same news, another system is not.
        var key = (intel ? "system " + ev.Module : ev.Character, wanted);
        var now = DateTime.UtcNow;
        if (rule.CooldownMs > 0 &&
            _lastFired.TryGetValue(key, out var last) &&
            (now - last).TotalMilliseconds < rule.CooldownMs)
        {
            if (Diagnostics.DevLog.Enabled)
                Diagnostics.DevLog.Note("alert", $"{ev.Character} {wanted}: in cooldown, feed/sound skipped");
            return;
        }

        _lastFired[key] = now;

        var alert = new Alert(ev.Timestamp, ev.Channel ?? ev.Character, ev.Kind, Describe(ev), colour);

        // The flash and the feed line always happen: one is invisible on a client
        // you are looking at anyway, and the other is a record. Only the sound is
        // silenced, because only the sound follows you out of the room.
        // "Only when I am not looking at it" is right for being shot at, which
        // is what farming sounds like, and wrong for losing the server. A
        // disconnect happens once, it does not repeat, and the client you are
        // staring at is not the one you will notice it on - the tool is being
        // watched, not that window. So it is always audible.
        var audible = rule.Sound && !_config.AlertsMuted;
        if (audible && rule.OnlyWhenUnfocused && ev.Kind != EventKind.Disconnect && inFront)
            audible = false;

        if (audible) PlaySound(ev.Kind, rule, _config.AlertVolume, ev.FromPlayer);
        else if (Diagnostics.DevLog.Enabled)
        {
            // A notification that fired and was not heard, and why: the first
            // question after "was there one?" (15.12, an intel line under the
            // switch that silences everything).
            var why = !rule.Sound ? "the rule's sound is off"
                    : _config.AlertsMuted ? "all notification sound is switched off"
                    : "the client is in front";
            Diagnostics.DevLog.Note("sound", $"{wanted}: fired, no sound - {why}");
        }

        if (rule.Toast) Raised?.Invoke(alert);
    }

    /// <summary>
    /// Whether this rule paints anything on the tile of a client that is in
    /// front. Pure, so the two switches that were once one can be told apart in
    /// a test rather than on somebody's desk.
    ///
    /// Losing the server is the exception, the same one the sound makes: it
    /// happens once, it does not repeat, and the window you are staring at is
    /// not the one you will notice it on.
    /// </summary>
    public static bool Shows(AlertRule rule, EventKind kind, bool inFront) =>
        !rule.ShowOnlyWhenUnfocused || !inFront || kind == EventKind.Disconnect;

    /// <summary>
    /// The word the rule puts on the picture and in the name line. Short,
    /// upper case, the way a fleet says it.
    /// </summary>
    public static string LabelFor(LogEvent ev) => ev.Kind switch
    {
        EventKind.TackleOnUs => ev.Module switch
        {
            "Scrambler" => "SCRAM",
            "Disruptor" => "POINT",
            _ => "TACKLE",
        },
        EventKind.DamageIn => ev.FromPlayer ? "PVP" : "PVE",
        EventKind.Decloak => "DECLOAK",
        EventKind.Jammed => "JAM",
        EventKind.TargetLocksBroken => "JAM",
        EventKind.JamByUs => "JAMMED",
        EventKind.CapDrainedFromUs => "NEUT",
        EventKind.RemoteRepairReceived => "REPS",
        EventKind.CapTransferReceived => "CAP",
        EventKind.Disconnect => "DROP",
        EventKind.HoldFull => "FULL",
        EventKind.Depleted => "EMPTY",
        EventKind.WormholeCollapsed => "HOLE",
        EventKind.NotShooting => "NO DPS",
        EventKind.Intel => string.IsNullOrEmpty(ev.Module) ? "INTEL" : ev.Module.ToUpperInvariant(),
        _ => ev.Kind.ToString().ToUpperInvariant(),
    };

    /// <summary>The rule's colour, or its kind's built-in one.</summary>
    public static Color ColourFor(AlertRule rule, LogEvent ev)
    {
        if (rule.Look.Colour.Length > 0 && Parse(rule.Look.Colour) is { } chosen) return chosen;
        if (ev.Kind == EventKind.DamageIn && ev.FromPlayer) return PvpColour;
        return Colours.TryGetValue(ev.Kind, out var c) ? c : Colors.White;
    }

    private static Color? Parse(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); return null; }
    }

    private static string Describe(LogEvent ev) => ev.Kind switch
    {
        EventKind.TackleOnUs =>
            $"TACKLED by {ev.Actor ?? "unknown"} ({ev.Module})",

        EventKind.DamageIn =>
            $"{(ev.FromPlayer ? "PvP" : "PvE")} damage: {ev.Amount} from {ev.Actor ?? "unknown"}"
            + (ev.Module is null ? "" : $" ({ev.Module})"),

        // Worth being precise in the UI: the game does not say who caused it,
        // only what we came too close to.
        EventKind.Decloak =>
            $"Cloak dropped near {ev.Actor ?? "an object"}",

        EventKind.Jammed          => $"Jammed by {ev.Actor ?? "unknown"}",
        EventKind.TargetLocksBroken => $"Target locks broken by {ev.Actor ?? "unknown"}",
        EventKind.JamByUs          => $"Jammed {ev.Actor ?? "a target"}" + (ev.Module is null ? "" : $" ({ev.Module})"),
        EventKind.CapDrainedFromUs => $"Cap drained: {ev.Amount} GJ by {ev.Actor ?? "unknown"}",
        EventKind.CapTransferReceived => $"Capacitor in: {ev.Amount} GJ from {ev.Actor ?? "unknown"}",
        EventKind.Disconnect       => "Disconnected from server",
        EventKind.HoldFull         => $"Cargo hold full ({ev.Module ?? "mining module"} stopped)",
        EventKind.Depleted         => $"Resource depleted ({ev.Module ?? "mining module"} stopped)",
        EventKind.WormholeCollapsed => "The wormhole collapsed behind you",
        EventKind.NotShooting      => "Stopped shooting while the fleet fights",
        EventKind.Intel            => $"{ev.Module}: {ev.Actor ?? "?"} > {ev.Text}",
        EventKind.Jump             => $"Jumped to {ev.Actor}",
        EventKind.Undock           => $"Undocked into {ev.Actor}",
        _ => ev.Text,
    };

    /// <summary>
    /// Plays a rule's sound at a rule's volume.
    ///
    /// Everything goes through the media stack now, including wav files, which
    /// used to go through SoundPlayer. SoundPlayer has no volume at all - not a
    /// quiet one, none - so for as long as it was on the path a per-rule volume
    /// was impossible for exactly the files people actually use.
    ///
    /// A rule with no file of its own plays the sound Windows itself would, by
    /// reading the scheme and playing that file rather than by asking
    /// SystemSounds - which also has no volume. The sound is the same one the
    /// player already knows; it can simply be turned down now. If the scheme
    /// says nothing, or the file it names is gone, SystemSounds is still there
    /// and still loud.
    /// </summary>
    private static void PlaySound(EventKind kind, AlertRule rule, int master, bool fromPlayer = false)
    {
        var volume = Math.Clamp(rule.Volume, 0, 100) / 100.0
                   * Math.Clamp(master, 0, 100) / 100.0;

        // Silence asked for is silence, not a quiet noise.
        if (volume <= 0)
        {
            Diagnostics.DevLog.Note("sound", $"{rule.Kind}: volume 0 (rule {rule.Volume}%, all {master}%) - silent");
            return;
        }

        var own = rule.SoundFile.Length > 0 ? rule.SoundFile : null;
        var scheme = own is null ? SchemeSound(kind, fromPlayer) : null;

        if (PlayFile(own ?? scheme, volume))
        {
            Diagnostics.DevLog.Note("sound", $"{rule.Kind}: {(own is null ? "scheme" : "own")} file {System.IO.Path.GetFileName(own ?? scheme)} at {volume:P0}");
            return;
        }

        Diagnostics.DevLog.Note("sound", $"{rule.Kind}: no file to play ({(own is null ? scheme is null ? "the scheme has none" : $"scheme file {scheme} missing" : $"own file {own} missing")}) - Windows sound instead");

        try
        {
            // The last resort, at whatever volume Windows feels like: better a
            // loud alert than a silent one.
            switch (kind)
            {
                case EventKind.TackleOnUs:
                case EventKind.Disconnect:
                case EventKind.Intel:
                case EventKind.DamageIn when fromPlayer:
                    SystemSounds.Exclamation.Play();
                    break;
                case EventKind.DamageIn:
                    SystemSounds.Hand.Play();
                    break;
                default:
                    SystemSounds.Asterisk.Play();
                    break;
            }
        }
        catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); /* no audio device */ }
    }

    /// <summary>
    /// The file Windows would play for this kind, out of the sound scheme the
    /// player chose. Null when the scheme does not say, which is normal on a
    /// machine set to "no sounds".
    /// </summary>
    private static string? SchemeSound(EventKind kind, bool fromPlayer)
    {
        var name = kind switch
        {
            EventKind.TackleOnUs => "SystemExclamation",
            EventKind.Disconnect => "SystemExclamation",
            EventKind.Intel => "SystemExclamation",
            EventKind.DamageIn when fromPlayer => "SystemExclamation",
            EventKind.DamageIn => "SystemHand",
            _ => "SystemAsterisk",
        };

        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                $@"AppEvents\Schemes\Apps\.Default\{name}\.Current");

            var path = key?.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(path)) return null;

            path = Environment.ExpandEnvironmentVariables(path);
            return System.IO.File.Exists(path) ? path : null;
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // A locked-down machine, or a scheme with nothing in it.
            return null;
        }
    }

    /// <summary>
    /// One player per file, kept: opening a decoder on every alert is a stutter
    /// under fire, and a repeat should be a seek to zero rather than a start.
    ///
    /// wav, mp3, wma, m4a, aac - whatever Windows itself can decode. Not ogg or
    /// flac: it has no decoder for those out of the box, and the alert would be
    /// silence.
    /// </summary>
    private static readonly Dictionary<string, MediaPlayer> Media = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files that opened and could not be played. Not tried again: the caller's fallback sounds instead.</summary>
    private static readonly HashSet<string> Unplayable = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Plays a file at a volume. False if it cannot, so the caller falls back.</summary>
    private static bool PlayFile(string? path, double volume)
    {
        if (string.IsNullOrEmpty(path) || Unplayable.Contains(path)) return false;

        try
        {
            if (!System.IO.File.Exists(path))
            {
                Diagnostics.Problems.SoundMissing.ReportOnce(path);
                return false;
            }

            // MediaPlayer belongs to the thread that made it. Alerts are handled
            // on the UI thread by design (the host marshals them there), and so
            // is the preview button, so this is always that thread.
            if (!Media.TryGetValue(path, out var media))
            {
                media = new MediaPlayer();

                // A file that opens and then cannot be decoded fails later, on
                // its own: without this the alert was silent and nothing said why.
                var file = System.IO.Path.GetFileName(path);
                media.MediaFailed += (_, e) =>
                {
                    Diagnostics.DevLog.Note("sound", $"{file} failed to play [{Diagnostics.ErrorCodes.Of(e.ErrorException)}]: {e.ErrorException.Message}");
                    Diagnostics.Problems.SoundFailed.ReportOnce(path, e.ErrorException);

                    // Kept, it answered "played" to every later alert of its rule,
                    // and the rule was silent for good.
                    Unplayable.Add(path);
                    if (Media.Remove(path, out var failed)) failed.Close();
                };

                media.Open(new Uri(path));
                Media[path] = media;
            }

            media.Volume = Math.Clamp(volume, 0, 1);
            media.Stop();
            media.Position = TimeSpan.Zero;
            media.Play();
            return true;
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            // A file the player renamed, moved or never had. Falling through to
            // the system sound keeps the alert, which is the part that matters.
            return false;
        }
    }
}
