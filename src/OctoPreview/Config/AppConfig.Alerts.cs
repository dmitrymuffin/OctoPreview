using System.Collections.Generic;

namespace OctoPreview.Config;

public sealed partial class AppConfig
{
    /// <summary>
    /// The rules a fresh config starts with, one per event the tool can raise.
    /// A config written before a kind existed gets that kind's rule added on
    /// load (see Normalise), so a new alert is never invisible to an old file.
    /// </summary>
    public static List<AlertRule> DefaultAlerts()
    {
        // Silent until the player wants a sound: every rule starts with its sound
        // off, and is turned on rule by rule.
        // Except the intel rule: it does nothing until the player has picked a
        // channel and typed systems, and then the sound is what it is for.
        //
        // And every rule starts off (owner, 28.12, for the first release:
        // "все уведомления по умолчанию выключены... это все нужно будет
        // настроить и активировать руками"). The looks and cooldowns below are
        // what a rule wears the moment it is turned on.
        var rules = AllAlerts();
        foreach (var rule in rules)
        {
            rule.Enabled = false;
            if (rule.Kind != OctoPreview.Alerts.IntelWatch.Rule) rule.Sound = false;
        }
        return rules;
    }

    // What a fight looks like with these, owner 14.12: not a garland. Only what
    // a pilot drops everything for moves - a scram, a point, the server gone -
    // and that breathes rather than blinks, for five seconds. Everything else
    // stands still: a wash and a word for a moment worth a glance, a wash for
    // a capsuleer's fire while it lasts, a bare word for what happens all the
    // time. Each of them is one of the three ready looks on the rule's page
    // (see Alerts.LookPreset) or the bare word.
    private static List<AlertRule> AllAlerts() => new()
    {
        // A scrambler and a disruptor are different lines and different
        // rules. The log writes a tackle once, when the module goes on, so it
        // cannot last "while it lasts": five seconds and out.
        new AlertRule { Kind = "TackleScram",       CooldownMs = 5000, Look = Alarm(5000) },
        new AlertRule { Kind = "TacklePoint",       CooldownMs = 5000, Look = Alarm(5000) },

        // The same log line, two rules: a rat shooting you is farming and a
        // capsuleer shooting you is the alert. Both are quiet by default on
        // the client you are looking at - a chime every three seconds on the
        // window you are fighting in is noise, and the tile is lit anyway.
        // Both hold while the damage keeps coming: flows, not moments - and a
        // flow does not blink. It did: every tile under fire, twice a second,
        // for the whole fight.
        new AlertRule { Kind = "DamageInPvp",       CooldownMs = 3000, MinAmount = 1, Look = Noticeable(0) },
        new AlertRule { Kind = "DamageInPve",       CooldownMs = 4000, MinAmount = 1, Look = Quiet(0) },

        // Repair coming in, as a flow too. Off by default: it is the one that
        // says things are going well, and a tile lit for good news is a tile
        // that cries wolf. There for logi pilots and for "am I being repped".
        new AlertRule { Kind = "RemoteRepairReceived", Enabled = false, Sound = false, CooldownMs = 5000, MinAmount = 1, Look = Quiet(0) },

        // Capacitor coming in down a chain, as a flow too: the word CAP on the
        // preview while it keeps coming - "my ship is in the chain". Off by
        // default, for the same reason as the repair: good news is quiet.
        new AlertRule { Kind = "CapTransferReceived", Enabled = false, Sound = false, CooldownMs = 5000, MinAmount = 1, Look = Quiet(0) },

        new AlertRule { Kind = "Decloak",           CooldownMs = 3000, Look = Noticeable(3000) },
        new AlertRule { Kind = "Jammed",            CooldownMs = 5000, Look = Noticeable(3000) },

        // Our own jam landing: the word, steady, for the length of a glance,
        // and no sound - an ECM pilot hears this every cycle of every module.
        new AlertRule { Kind = "JamByUs",           CooldownMs = 3000, Sound = false, Look = Quiet(4000) },
        new AlertRule { Kind = "CapDrainedFromUs",  CooldownMs = 6000, Sound = false, Look = Quiet(3000) },
        new AlertRule { Kind = "Disconnect",        CooldownMs = 0, Look = Alarm(5000) },

        // Every miner's modules finish within a cycle of each other, and each
        // writes its own line: a cooldown turns three lines into one chime.
        new AlertRule { Kind = "HoldFull",          CooldownMs = 10000, Look = Noticeable(3000) },
        new AlertRule { Kind = "Depleted",          CooldownMs = 10000, Look = Noticeable(3000) },
        new AlertRule { Kind = "WormholeCollapsed", CooldownMs = 5000, Look = Noticeable(3000) },

        // A window that shot and went quiet while the fleet still shoots. The
        // word holds while it lasts and goes the moment the guns are back; no
        // line in the feed and a long cooldown, so a slow evening does not
        // turn into a drum (owner 20.11: no settings, no shouting).
        new AlertRule { Kind = "NotShooting",       CooldownMs = 120000, Toast = false, Look = Quiet(0) },

        // Somebody named one of the player's systems in an intel channel
        // (owner 15.12, for nullsec). A sound and a line in the feed, once a
        // system in ten seconds. Nothing on the previews as it comes: every
        // client with the channel open would lose its picture at once, at the
        // moment the pictures matter - the look is there for whoever wants it.
        new AlertRule { Kind = OctoPreview.Alerts.IntelWatch.Rule, CooldownMs = 10000, Look = Unseen(5000) },
    };

    // Every default shows its word in the stack on the picture and on the line
    // of a compact list, and none of them on the name line: the stack says the
    // same thing larger and in its place, and a word on the name strip was more
    // in the way than of use. A player who wants it there ticks it per rule.

    /// <summary>The "alarm" look: a strong wash and a large word, breathing once a second. For the things that get you killed.</summary>
    public static AlertLook Alarm(int durationMs) => Ready(OctoPreview.Alerts.LookPreset.Alarm, durationMs);

    /// <summary>The "noticeable" look: a wash and the word, standing still. For a moment worth a glance, and for a fight while it lasts.</summary>
    public static AlertLook Noticeable(int durationMs) => Ready(OctoPreview.Alerts.LookPreset.Noticeable, durationMs);

    private static AlertLook Ready(OctoPreview.Alerts.LookPreset preset, int durationMs)
    {
        var look = new AlertLook { DurationMs = durationMs, Caption = false };
        preset.ApplyTo(look);
        return look;
    }

    /// <summary>Nothing on the preview or in a compact list: heard and written in the feed only.</summary>
    public static AlertLook Unseen(int durationMs) => new()
    {
        Fill = false, Overlay = false, Row = false,
        Blink = Blink.Steady, PeriodMs = 500, DurationMs = durationMs, Caption = false,
    };

    /// <summary>The word only, steady, no wash. For what happens all the time.</summary>
    public static AlertLook Quiet(int durationMs) => new()
    {
        Fill = false, Overlay = true,
        Blink = Blink.Steady, PeriodMs = 500, DurationMs = durationMs, Caption = false,
    };

    /// <summary>
    /// The looks the rules started with until 14.12: a wash and a word
    /// blinking twice a second on the alarms - PvP damage among them, for the
    /// whole fight - and a pulse on everything worth a glance. A rule that
    /// still wears one of them was never set by anybody, and gets today's
    /// look for its kind, once (<see cref="CalmLooks"/>). What is the rule's
    /// own stays: its word, its colour, how long it shows, its sound, and
    /// whether it is on at all.
    /// </summary>
    private void CalmTheOldLooks()
    {
        static bool Wears(AlertLook look, int strength, Blink blink, int periodMs) =>
            look.Fill && look.FillStrength == strength && look.Overlay
            && look.WordScale == 100 && look.WordAt == AlertLook.WordPlace.Centre
            && look.Blink == blink && look.PeriodMs == periodMs;

        var today = AllAlerts();
        foreach (var rule in Alerts)
        {
            // The five seconds every load gave "window not shooting" in place
            // of "while it lasts" (see AlertLook.CanLast): nobody chose them.
            if (string.Equals(rule.Kind, "NotShooting", System.StringComparison.OrdinalIgnoreCase) && rule.Look.DurationMs == 5000)
                rule.Look.DurationMs = 0;

            if (!Wears(rule.Look, 40, Blink.Blink, 500) && !Wears(rule.Look, 30, Blink.Pulse, 1000)) continue;

            var now = today.Find(r => string.Equals(r.Kind, rule.Kind, System.StringComparison.OrdinalIgnoreCase));
            if (now is null || OctoPreview.Alerts.LookPreset.Of(now.Look) is not { } preset) continue;

            preset.ApplyTo(rule.Look);
            Diagnostics.DevLog.Note("config", $"{rule.Kind}: the old default look became \"{preset.Name}\"");
        }
    }
}
