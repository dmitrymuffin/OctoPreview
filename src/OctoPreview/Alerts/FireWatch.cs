using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Logs;

namespace OctoPreview.Alerts;

/// <summary>
/// Notices a window that has stopped shooting while the rest of its fleet
/// keeps at it - the alt whose guns ran dry, lost their target or never got
/// the next one. Owner 20.11: it works on its own, with nothing to set up,
/// and it keeps quiet about everybody it is not about.
///
/// A pilot is silent when all of this holds:
/// <list type="bullet">
/// <item>they shot in this fight - a hit or a miss of their own within
/// <see cref="FightMemory"/>. A logi pilot, or a window nothing happened
/// to, never shot, so it is never silent;</item>
/// <item>they have not shot for <see cref="Limits.Silence"/> - and, when
/// their last shot was a missile, for <see cref="Limits.MissileFlight"/>
/// more - and for longer than they have been quiet between shots in this
/// fight already (<see cref="OwnRhythm"/>);</item>
/// <item>they have not repaired or passed capacitor in that time - a pilot
/// who switched to reps is working;</item>
/// <item>nearly everyone else of the fleet who is in the fight, in the same
/// system, shot within <see cref="Recent"/> (<see cref="Needed"/>).</item>
/// </list>
/// Once it holds it stays until the pilot shoots, or until the fleet has not
/// been shooting like that for <see cref="Hold"/>.
///
/// Missiles, owner 07.12: the log writes a missile when it hits, not when
/// it is fired, so after a change of target a missile window is quiet for
/// the lock and the whole flight - and was called silent with its torpedoes
/// still on the way. Both pauses are the player's to set, on the rule.
///
/// The first rule was fifteen seconds of quiet while anybody at all had shot
/// in the last five. Owner 14.12: a garland at the worst moment. Played back
/// over his own evening of 06.12, seven shooters for 2.7 hours, it lit 1,308
/// times - 68 an hour on each window - half of them for five seconds or less,
/// 129 of them within ten seconds of having gone out. Three things were wrong
/// with it. Quiet for 15-60 seconds is what shooting rats looks like: a
/// target dies, the next is locked, the drones fly over. "Anybody shot in the
/// last five seconds" comes and goes with every volley, and the light with
/// it. And one quiet neighbour out of six was enough to call it a fight the
/// pilot was missing. Each of the three has its answer above; on the same
/// evening they light 4-6 times an hour on a window.
///
/// Pure: the clock and the fleets come in from outside, so a test can play
/// a whole fight out in numbers.
/// </summary>
public sealed class FireWatch
{
    /// <summary>How long a shooter may be quiet before it counts: a reload, a new target and the way to it fit inside.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(30);

    /// <summary>What a missile window gets on top: a cruise missile at range flies for up to twenty seconds.</summary>
    public static readonly TimeSpan MissileFlight = TimeSpan.FromSeconds(15);

    /// <summary>The two pauses, as the rule sets them.</summary>
    public sealed record Limits(TimeSpan Silence, TimeSpan MissileFlight)
    {
        public static readonly Limits Default = new(FireWatch.Silence, FireWatch.MissileFlight);

        /// <summary>
        /// From the rule's seconds, null for the default. Kept short of
        /// <see cref="FightMemory"/>, past which nobody is in the fight to be
        /// silent in.
        /// </summary>
        public static Limits From(int? silenceSeconds, int? missileSeconds)
        {
            var silence = TimeSpan.FromSeconds(Math.Clamp(silenceSeconds ?? (int)FireWatch.Silence.TotalSeconds, 5, 120));
            var flight = TimeSpan.FromSeconds(Math.Clamp(missileSeconds ?? (int)FireWatch.MissileFlight.TotalSeconds, 0, 60));
            return new Limits(silence, flight);
        }

        public TimeSpan For(bool missiles) => missiles ? Silence + MissileFlight : Silence;
    }

    /// <summary>What "shooting now" means for the rest of the fleet: within a change of target, not within one volley.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromSeconds(15);

    /// <summary>How far back "shot in this fight" reaches. Past it the pilot is out of the fight, not silent in it.</summary>
    public static readonly TimeSpan FightMemory = TimeSpan.FromMinutes(3);

    /// <summary>How long a silence stays lit after the fleet stopped shooting like one: the light does not follow the volleys.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(10);

    /// <summary>
    /// A window's own rhythm: it is not silent until it has been quiet for
    /// this many times the longest pause it took between shots lately, up to
    /// <see cref="RhythmCap"/>. A rapid launcher reloads for forty seconds
    /// every time, and that is not news the second time.
    /// </summary>
    public const double OwnRhythm = 1.5;
    public static readonly TimeSpan RhythmCap = TimeSpan.FromSeconds(90);
    private const int RhythmGaps = 10;

    /// <summary>
    /// How many of the others in the fight must be shooting for one quiet
    /// window to be the odd one out: four in five, and one of them may always
    /// be quiet too - two dry windows out of three both light.
    /// </summary>
    public static int Needed(int others) =>
        Math.Max(1, Math.Min(others - 1, (int)Math.Ceiling(others * 0.8)));

    private readonly Dictionary<string, DateTime> _shot = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _helped = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The last shot each silence was announced for, so it is told once and not every second.</summary>
    private readonly Dictionary<string, DateTime> _told = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What each pilot last shot with, and whether it was a missile.</summary>
    private readonly Dictionary<string, (string Weapon, bool Missile)> _weapon = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The silences that are lit, and when the fleet last shot like one around each.</summary>
    private readonly Dictionary<string, DateTime> _lit = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each pilot's last pauses between shots, in seconds - the ones nobody was told about.</summary>
    private readonly Dictionary<string, List<double>> _gaps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Silences that ended with a shot since the last look: who, and how long they were quiet.</summary>
    private readonly List<(string Pilot, TimeSpan Quiet, bool Missile)> _back = new();

    // The weapon on a damage line is the ammunition for a launcher and the gun
    // for a turret; a Russian client's hint gives the English name, and the
    // Russian words are there for a line without one.
    private static readonly System.Text.RegularExpressions.Regex MissileRe = new(
        "missile|torpedo|rocket|ракет|торпед", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Whether a damage line's weapon is a missile of any kind.</summary>
    public static bool IsMissile(string? weapon) => !string.IsNullOrEmpty(weapon) && MissileRe.IsMatch(weapon);

    /// <summary>One event, as it arrives.</summary>
    public void Note(LogEvent ev, DateTime now)
    {
        switch (ev.Kind)
        {
            case EventKind.DamageOut:
            case EventKind.MissOut:
                // A silence that was told about and is over now: kept for the
                // diagnostic log, which is how the pauses get tuned.
                if (_shot.TryGetValue(ev.Character, out var before))
                {
                    if (_told.TryGetValue(ev.Character, out var told) && told == before)
                        _back.Add((ev.Character, now - before, _weapon.TryGetValue(ev.Character, out var w) && w.Missile));
                    else
                        Learn(ev.Character, now - before);
                }

                _lit.Remove(ev.Character);

                _shot[ev.Character] = now;
                if (!string.IsNullOrWhiteSpace(ev.Module)) _weapon[ev.Character] = (ev.Module!, IsMissile(ev.Module));
                break;

            case EventKind.RemoteRepairGiven:
            case EventKind.CapTransferGiven:
                _helped[ev.Character] = now;
                break;
        }
    }

    /// <summary>
    /// A pause between two shots that nobody was told about is the window's
    /// own rhythm. One that was lit is not: a silence must not teach the rule
    /// that silence is usual.
    /// </summary>
    private void Learn(string pilot, TimeSpan gap)
    {
        if (gap < TimeSpan.FromSeconds(2) || gap > FightMemory) return;

        if (!_gaps.TryGetValue(pilot, out var gaps)) _gaps[pilot] = gaps = new List<double>();
        gaps.Add(gap.TotalSeconds);
        if (gaps.Count > RhythmGaps) gaps.RemoveAt(0);
    }

    /// <summary>The pause this pilot gets right now: the rule's, or their own rhythm when that is longer.</summary>
    private TimeSpan PauseOf(string pilot, Limits limits)
    {
        var pause = limits.For(Missiles(pilot));
        if (!_gaps.TryGetValue(pilot, out var gaps) || gaps.Count == 0) return pause;

        var own = TimeSpan.FromSeconds(Math.Min(RhythmCap.TotalSeconds, OwnRhythm * gaps.Max()));
        return own > pause ? own : pause;
    }

    /// <summary>
    /// Everybody silent right now, and which of them fell silent since the
    /// last look - those are the ones worth a line in the diagnostic log.
    /// </summary>
    public (IReadOnlyList<string> Silent, IReadOnlyList<string> New) Check(
        DateTime now, IEnumerable<IReadOnlyCollection<string>> fleets, Func<string, string?> systemOf, Limits? limits = null)
    {
        limits ??= Limits.Default;
        var silent = new List<string>();
        var fresh = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var fleet in fleets)
        {
            foreach (var pilot in fleet)
            {
                if (!seen.Add(pilot)) continue;

                if (!Quiet(pilot, now, limits))
                {
                    _lit.Remove(pilot);
                    continue;
                }

                // Lit, it holds through a lull around it; unlit, it takes the
                // fleet shooting to light it.
                if (FleetShoots(pilot, fleet, now, systemOf)) _lit[pilot] = now;
                else if (!_lit.TryGetValue(pilot, out var last) || now - last > Hold)
                {
                    _lit.Remove(pilot);
                    continue;
                }

                silent.Add(pilot);
                var shot = _shot[pilot];
                if (!_told.TryGetValue(pilot, out var told) || told != shot)
                {
                    _told[pilot] = shot;
                    fresh.Add(pilot);
                }
            }
        }

        return (silent, fresh);
    }

    /// <summary>The pilot's own half: shot in this fight, quiet past their pause, and not busy repairing.</summary>
    private bool Quiet(string pilot, DateTime now, Limits limits)
    {
        if (!_shot.TryGetValue(pilot, out var shot)) return false;

        var pause = PauseOf(pilot, limits);
        var quiet = now - shot;
        if (quiet < pause || quiet > FightMemory) return false;

        return !_helped.TryGetValue(pilot, out var helped) || now - helped >= pause;
    }

    /// <summary>
    /// The fleet's half: of the others who shot in this fight and are in the
    /// same system, how many shot just now, and whether that is nearly all.
    /// </summary>
    private bool FleetShoots(string pilot, IReadOnlyCollection<string> fleet, DateTime now, Func<string, string?> systemOf)
    {
        var (shooting, inFight) = Others(pilot, fleet, now, systemOf);
        return inFight > 0 && shooting.Count >= Needed(inFight);
    }

    private (List<string> Shooting, int InFight) Others(string pilot, IReadOnlyCollection<string> fleet, DateTime now, Func<string, string?> systemOf)
    {
        var shooting = new List<string>();
        var inFight = 0;
        var here = systemOf(pilot);
        foreach (var other in fleet)
        {
            if (string.Equals(other, pilot, StringComparison.OrdinalIgnoreCase)) continue;
            if (!_shot.TryGetValue(other, out var theirs) || now - theirs > FightMemory) continue;

            // Elsewhere is not "next to you and shooting": a window in another
            // system has the yellow system line for that.
            var there = systemOf(other);
            if (!string.IsNullOrEmpty(here) && !string.IsNullOrEmpty(there) &&
                !string.Equals(here, there, StringComparison.OrdinalIgnoreCase)) continue;

            inFight++;
            if (now - theirs <= Recent) shooting.Add(other);
        }

        return (shooting, inFight);
    }

    private bool Missiles(string pilot) => _weapon.TryGetValue(pilot, out var w) && w.Missile;

    /// <summary>
    /// One silence in words, for the diagnostic log: how long, against which
    /// pause, with what, and who of the fleet kept shooting. A player who
    /// thinks it lit too early sends this line, and the pause is set from it.
    /// </summary>
    public string Explain(string pilot, DateTime now, IReadOnlyCollection<string> fleet, Func<string, string?> systemOf, Limits? limits = null)
    {
        limits ??= Limits.Default;
        if (!_shot.TryGetValue(pilot, out var shot)) return $"{pilot}: never shot";

        var missiles = Missiles(pilot);
        var weapon = _weapon.TryGetValue(pilot, out var w) ? w.Weapon : "?";
        var rule = limits.For(missiles);
        var pause = PauseOf(pilot, limits);
        var (shooting, inFight) = Others(pilot, fleet, now, systemOf);
        var who = shooting.Select(o => $"{o} {(now - _shot[o]).TotalSeconds:F0}s ago in {systemOf(o) ?? "?"}");

        return $"{pilot} quiet {(now - shot).TotalSeconds:F0}s, pause {pause.TotalSeconds:F0}s " +
               $"({(missiles ? $"missiles: {limits.Silence.TotalSeconds:F0}+{limits.MissileFlight.TotalSeconds:F0}" : "no missiles")}" +
               $"{(pause > rule ? $"; own rhythm: longest pause lately {_gaps[pilot].Max():F0}s" : "")}), " +
               $"last shot {weapon}, in {systemOf(pilot) ?? "?"}; " +
               $"shooting {shooting.Count} of {inFight} in the fight, {Needed(Math.Max(1, inFight))} needed: {string.Join(", ", who)}";
    }

    /// <summary>The silences that ended with a shot since the last call: who, how long, and with missiles or not.</summary>
    public IReadOnlyList<(string Pilot, TimeSpan Quiet, bool Missile)> Ended()
    {
        var ended = _back.ToList();
        _back.Clear();
        return ended;
    }
}
