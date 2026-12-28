using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace OctoPreview.Logs;

/// <summary>
/// Turns raw gamelog lines into <see cref="LogEvent"/>.
///
/// The rules below were derived from - and measured against - a 5185 file,
/// 320072 event line local corpus: 99.9956% of lines classify and parse their
/// fields, the remainder being localised miss lines and one degenerate
/// zero-amount remote repair with an empty source name.
///
/// Direction is taken from the leading colour code rather than from the English
/// preposition, because the colour is identical on every client language:
///   red family    (ffcc0000 / ffe57f7f) - something is happening TO US
///   cyan family   (ff00ffff / ff7fffff) - we are doing it to someone else
///   ffccff66                            - remote assistance, direction from to/by
///   ffffffff                            - tackle
/// </summary>
public static class CombatParser
{
    // [ 2025.07.30 08:14:35 ] (combat) ...
    private static readonly Regex LineRe = new(
        @"^\[ (?<ts>\d{4}\.\d{2}\.\d{2} \d{2}:\d{2}:\d{2}) \] \((?<ch>[A-Za-z]+|None)\) (?<body>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex LeadColorRe = new(
        @"^<color=0x(?<c>[0-9a-fA-F]{8})>", RegexOptions.Compiled);

    // A localised client wraps names as <localized hint="English Name">Local Name*.
    // The hint carries the English name, so we substitute it in and get
    // language-independent module and ship names for free.
    private static readonly Regex LocalizedRe = new(
        "<localized hint=\"(?<en>[^\"]*)\">(?<loc>[^<*]*)\\*?", RegexOptions.Compiled);

    private static readonly Regex TagRe = new(@"<[^>]*>", RegexOptions.Compiled);

    // "from"/"to" in English, "из"/"на" in Russian. The direction itself comes
    // from the colour code and never from this word - all this decides is where
    // the number ends and the name begins.
    private static readonly Regex DamageHeadRe = new(
        @"^(?<amt>\d+)\s+(?:from|to|из|на)\s+(?<actor>.+)$", RegexOptions.Compiled);

    private static readonly Regex CapHeadRe = new(
        // The verb is one of three; "any word or two" took the first word of who did it
        // for a part of the verb - "neutralized Bhaalgorn" left nobody (real logs, 28.12).
        @"^(?<amt>[+-]?\d+)\s*GJ\s+energy\s+(?<verb>neutralized|drained\s+from|drained\s+to|\w+)\s*(?<actor>.*)$", RegexOptions.Compiled);

    // "+0 ГДж энергии извлечено из X" and "-25 ГДж энергии извлечено и передано X".
    private static readonly Regex CapHeadRuRe = new(
        @"^(?<amt>[+-]?\d+)\s*ГДж\s+энергии\s+извлечено(?:\s+и\s+передано)?\s*(?:из\s+)?(?<actor>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex RemoteHeadRe = new(
        @"^(?<amt>[\d.,]+)\s+remote\s+(?<what>.+?)\s+(?<dir>to|by)\s*(?<actor>.*)$", RegexOptions.Compiled);

    // Russian says who did what to whom with a verb rather than a preposition:
    // "получено дистанционным ремонтом от X" is somebody repairing us, and
    // "отремонтировано X" is us repairing them. Reading it as the English
    // pattern failed, and a failed match defaults to "given" - so on a Russian
    // client every repair anybody gave us was reported as one we gave away.
    private static readonly Regex RemoteHeadRuRe = new(
        @"^(?<amt>[\d.,]+)\s+единиц[^\d]*?(?<dir>получено дистанционным ремонтом от|отремонтировано)\s*(?<actor>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex TackleRe = new(
        @"^Warp (?<type>scramble|disruption) attempt\s+from\s+(?<src>.+?)(?:\s+to\s+(?<dst>.+))?$",
        RegexOptions.Compiled);

    // "Попытка варп-глушения: источник X, цель Y" - scrambling; "варп-подавления"
    // is disruption. Counted in the reference corpus: 5 498 of the first and 92
    // of the second.
    private static readonly Regex TackleRuRe = new(
        @"^Попытка варп-(?<type>глушения|подавления):\s*источник\s+(?<src>.+?),\s*цель\s+(?<dst>.+?)!?$",
        RegexOptions.Compiled);

    private static readonly Regex MissInRe = new(
        @"^(?<actor>.+?) misses you completely(?:\s+-\s+(?<weapon>.+))?$", RegexOptions.Compiled);

    private static readonly Regex MissOutRe = new(
        @"^(?:Your (?:group of )?)?(?<weapon>.+?) misses (?<target>.+?) completely(?:\s+-\s+.+)?$",
        RegexOptions.Compiled);

    // Russian client miss line. Rare - the reference corpus holds 10 of these
    // against 320072 lines - but leaving it out is the difference between a
    // parser that is complete and one that quietly drops events on a RU client.
    private static readonly Regex MissRuRe = new(
        @"^(?:Ваша группа |Ваш[аи]? )?(?<weapon>.+?) промахнул(?:ась|ся|ись) мимо (?<target>.+?)(?:\s+-\s+.+)?$",
        RegexOptions.Compiled);

    private static readonly Regex DecloakRe = new(
        @"^Your cloak deactivates due to proximity to a nearby (?<object>.+?)\.?$", RegexOptions.Compiled);

    private static readonly Regex DecloakRuRe = new(
        @"^Маскировка выключается: вы подлетели к объекту (?<object>.+?)\.?$", RegexOptions.Compiled);

    private static readonly Regex JammedRe = new(
        @"^You.re jammed by (?<actor>.+?)(?:\s+-\s+(?<module>.+))?$", RegexOptions.Compiled);

    /// <summary>
    /// Our ECM landing. The target first, then the word, then the module - the
    /// one line the client writes for a jam we put on someone; a cycle that
    /// fails to jam writes nothing at all.
    /// </summary>
    private static readonly Regex JamByUsRe = new(
        @"^(?<target>.+?) jammed\s+-\s+(?<module>.+)$", RegexOptions.Compiled);

    private static readonly Regex LocksBrokenRe = new(
        @"^Your target locks broken by (?<actor>.+?)(?:\s+-\s+(?<module>.+))?$", RegexOptions.Compiled);

    private static readonly Regex JumpRe = new(
        @"^Jumping from (?<from>.+?) to (?<to>.+?)\.?$", RegexOptions.Compiled);

    private static readonly Regex JumpRuRe = new(
        @"^Осуществляется прыжок из (?<from>.+?) в (?<to>.+?)\.?$", RegexOptions.Compiled);

    private static readonly Regex UndockRe = new(
        @"^Undocking from (?<station>.+?) to (?<system>.+?) solar system\.?$", RegexOptions.Compiled);

    private static readonly Regex UndockRuRe = new(
        @"^Выход из дока (?<station>.+?) в звездную систему (?<system>.+?)\.?$", RegexOptions.Compiled);

    private const string ColDamageIn  = "ffcc0000";
    private const string ColDamageOut = "ff00ffff";
    private const string ColCapIn     = "ffe57f7f";
    private const string ColCapOut    = "ff7fffff";
    private const string ColRemote    = "ffccff66";
    private const string ColTackle    = "ffffffff";
    private const string ColJam       = "77ffffff";

    private const string JammedPrefix = "You’re jammed";
    private const string JammedPrefixAscii = "You're jammed";

    /// <summary>Removes EVE markup, preferring the English name held in localized hints.</summary>
    public static string StripMarkup(string body)
    {
        var s = LocalizedRe.Replace(body, m => m.Groups["en"].Value);
        return TagRe.Replace(s, string.Empty).Replace('\t', ' ').Trim();
    }

    /// <summary>
    /// The six words EVE ends a damage line with, optionally carrying the amount
    /// a resist ate - in either language.
    ///
    /// The Russian six were counted the same way as the English ones, over 400
    /// Russian gamelogs out of two players' corpus: Попал 19 406, Пробил 6 211,
    /// Раздробил 4 397, Царапнул 3 268, Скользнул 2 673, Сокрушил 184, and the
    /// deflected tail written as "(Отражено 1684)". They were missing here,
    /// which cost the quality and the weapon on every Russian damage line.
    /// </summary>
    private static readonly Regex QualityRe = new(
        @"^(?:Hits|Penetrates|Grazes|Smashes|Glances Off|Wrecks" +
        @"|Попал|Пробил|Раздробил|Царапнул|Скользнул|Сокрушил)" +
        @"(?:\s*\((?:\d+\s+deflected|Отражено\s+\d+)\))?$",
        RegexOptions.Compiled);

    /// <summary>
    /// Splits "amount from actor - Weapon - Hits" into actor part, weapon, quality.
    ///
    /// Read from the RIGHT, never from the left. A target name can contain " - "
    /// itself - every structure in a wormhole does, because the system name is part
    /// of it: "343 from J000000 - Some Corp[TICKER](Fortizar) - Standup Point
    /// Defense Battery II - Hits". Splitting left-first hands back "J000000" as the
    /// target and the structure name as the weapon. That is 5 863 lines of this
    /// corpus, 2.2% of all combat, silently attributed to the wrong gun.
    ///
    /// The quality word is also occasionally doubled, the second copy carrying the
    /// deflected amount: "- Hits - Hits (1003 deflected)". Keep the informative one.
    /// </summary>
    private static (string Head, string? Module, string? Quality) TailSplit(string t)
    {
        var parts = t.Split(" - ", StringSplitOptions.None);
        for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();

        if (parts.Length == 1) return (parts[0], null, null);

        var end = parts.Length;                       // exclusive
        string? quality = null;

        if (QualityRe.IsMatch(parts[end - 1]))
        {
            quality = parts[end - 1];
            end--;
            if (end > 1 && QualityRe.IsMatch(parts[end - 1])) end--;
        }

        string? module = null;
        if (end > 1)
        {
            module = parts[end - 1];
            end--;
        }

        return (string.Join(" - ", parts[..end]), module, quality);
    }

    /// <summary>
    /// Parses one raw line. Returns null for lines that are not events
    /// (file banners, blank lines) - not for lines we merely fail to classify.
    /// </summary>
    public static LogEvent? Parse(string rawLine, string character)
    {
        if (string.IsNullOrEmpty(rawLine) || rawLine[0] != '[') return null;

        var lm = LineRe.Match(rawLine);
        if (!lm.Success) return null;

        if (!DateTime.TryParseExact(lm.Groups["ts"].Value, "yyyy.MM.dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var ts))
            return null;

        var channel = lm.Groups["ch"].Value;
        var body    = lm.Groups["body"].Value;
        var text    = StripMarkup(body);

        return channel switch
        {
            "combat" => ParseCombat(ts, character, body, text),
            "notify" => ParseNotify(ts, character, text),
            "None"   => ParseNavigation(ts, character, text),
            "info"   => IsDisconnect(text) ? Make(ts, character, EventKind.Disconnect, text) : null,
            _ => null,
        };
    }

    /// <summary>
    /// Losing the server, in the words the client actually uses.
    ///
    /// Counted over a year of one player's gamelogs: the clean close appeared
    /// 27 times and the interrupted socket 20, and only the first of them was
    /// being matched - so nearly half of the disconnects this tool exists to
    /// shout about went by in silence.
    ///
    /// The <c>info</c> channel carries several other things about connections,
    /// and none of them belongs here: "the cluster is not currently accepting
    /// connections", "could not connect to the specified address" and "the
    /// transport has not yet been connected" all happen at the login screen,
    /// to somebody who is looking straight at it and does not need telling.
    /// </summary>
    // Both languages, because a Russian client writes the Russian ones and
    // nothing else: 40 and 21 of them in the sample, against 10 and 20 of the
    // English pair. The socket watch notices a drop first; this is the record.
    private static readonly string[] DisconnectPhrases =
    {
        "The connection to the server was closed",
        "Network communication between your computer and the EVE Online server has been interrupted",
        "Разорвано соединение между вашим компьютером и сервером EVE Online",
        "Соединение с сервером было прервано",
    };

    private static bool IsDisconnect(string text) =>
        Array.Exists(DisconnectPhrases, p => text.StartsWith(p, StringComparison.Ordinal));

    private static LogEvent Make(DateTime ts, string ch, EventKind kind, string text,
        int amount = 0, string? actor = null, string? module = null, string? quality = null,
        bool fromPlayer = false) =>
        new()
        {
            Timestamp = ts, Character = ch, Kind = kind, Text = text,
            Amount = amount, Actor = actor, Module = module, Quality = quality,
            FromPlayer = fromPlayer,
        };

    /// <summary>
    /// A capsuleer, as the client names one on a combat line: "Fake Pilot 37[FAKE2](Megathron)"
    /// on damage, "Nighthawk = Fake Pilot 39 [FAKE6] =" or "Proteus [Fake Pilot 40] -" on
    /// capacitor warfare. Counted over a 6 000-file sample of the players' logs:
    /// 36 109 damage lines in the first shape, 128 203 from rats with a bare
    /// name, and nothing in between. An alliance ticker in angle brackets is
    /// allowed for, though the sample had none.
    /// </summary>
    private static readonly Regex PlayerActorRe = new(
        @"\[[^\]]*\]\s*(?:<[^>]*>)?\s*\([^)]*\)\s*$" +      // Pilot[CORP](Ship)
        @"|=\s*.+?\s*[\[(][^\])]*[\])]\s*=" +                // Ship = Pilot [CORP] =
        @"|\s\[[^\]]+\]\s*-?\s*$",                            // Ship [Pilot] -
        RegexOptions.Compiled);

    private static bool IsPlayer(string? actor) =>
        !string.IsNullOrEmpty(actor) && PlayerActorRe.IsMatch(actor);

    private static LogEvent? ParseCombat(DateTime ts, string ch, string body, string text)
    {
        var cm = LeadColorRe.Match(body);
        var color = cm.Success ? cm.Groups["c"].Value.ToLowerInvariant() : null;

        // --- Damage -----------------------------------------------------------
        if (color is ColDamageIn or ColDamageOut)
        {
            var (head, weapon, quality) = TailSplit(text);
            var hm = DamageHeadRe.Match(head);
            int.TryParse(hm.Groups["amt"].Value, out var amt);

            var actor = hm.Success ? hm.Groups["actor"].Value : null;
            return Make(ts, ch,
                color == ColDamageIn ? EventKind.DamageIn : EventKind.DamageOut,
                text, amt, actor, weapon, quality, IsPlayer(actor));
        }

        // --- Capacitor warfare -------------------------------------------------
        if (color is ColCapIn or ColCapOut)
        {
            var (head, module, _) = TailSplit(text);
            var hm = CapHeadRe.Match(head);
            if (!hm.Success) hm = CapHeadRuRe.Match(head);
            int.TryParse(hm.Groups["amt"].Value, out var amt);

            var actor = hm.Success ? hm.Groups["actor"].Value.Trim() : null;
            return Make(ts, ch,
                color == ColCapIn ? EventKind.CapDrainedFromUs : EventKind.CapDrainedByUs,
                text, Math.Abs(amt), actor, module, fromPlayer: IsPlayer(actor));
        }

        // --- Remote assistance --------------------------------------------------
        if (color == ColRemote)
        {
            var (head, module, _) = TailSplit(text);
            var hm = RemoteHeadRe.Match(head);
            var received = hm.Success && hm.Groups["dir"].Value == "by";

            if (!hm.Success)
            {
                hm = RemoteHeadRuRe.Match(head);
                received = hm.Success &&
                           hm.Groups["dir"].Value.StartsWith("получено", StringComparison.Ordinal);
            }

            int amt = 0;
            if (hm.Success)
                int.TryParse(hm.Groups["amt"].Value.Replace(",", "").Split('.')[0], out amt);

            // The same colour and the same shape carry capacitor as well as
            // hit points: "311 remote capacitor transmitted by Basilisk". Read
            // as repair, a capacitor chain swelled the repair figures with GJ.
            var capacitor = hm.Success && hm.Groups["what"].Value.Contains("capacitor", StringComparison.OrdinalIgnoreCase);
            var kind = capacitor
                ? (received ? EventKind.CapTransferReceived : EventKind.CapTransferGiven)
                : (received ? EventKind.RemoteRepairReceived : EventKind.RemoteRepairGiven);

            return Make(ts, ch, kind, text, amt,
                hm.Success ? hm.Groups["actor"].Value.Trim() : null,
                module);
        }

        // --- Our own jam ----------------------------------------------------------
        // Before the tackle: it opens with the same white, and read as tackle
        // it was somebody else's and went nowhere. Never a line about us - that
        // one is "You're jammed by" and is handled below.
        if (!text.StartsWith("You", StringComparison.Ordinal) && JamByUsRe.Match(text) is { Success: true } jm)
            return Make(ts, ch, EventKind.JamByUs, text, 0, jm.Groups["target"].Value.Trim(), jm.Groups["module"].Value.Trim(),
                fromPlayer: IsPlayer(jm.Groups["target"].Value));

        // --- Tackle -------------------------------------------------------------
        if (color == ColTackle)
        {
            var tm = TackleRe.Match(text);
            if (!tm.Success) tm = TackleRuRe.Match(text);

            // The client marks the line about *us* by naming us as the target,
            // and one we caused by naming us as the source. Everything else is
            // grid noise and must never raise an alarm, or the tool cries wolf
            // in every fleet fight.
            //
            // Both languages, because this is the one alert the whole tool
            // exists for, and in Russian it read as somebody else's tackle:
            // 676 such lines in a single sample of the players' corpus, not one
            // of which raised anything.
            var onUs = text.EndsWith("you!", StringComparison.Ordinal)
                    || text.EndsWith("вы!", StringComparison.Ordinal);

            var byUs = Regex.IsMatch(text, @"\bfrom\s+you\s+to\b")
                    || Regex.IsMatch(text, @"источник\s+вы\s*,");

            var kind = onUs ? EventKind.TackleOnUs
                     : byUs ? EventKind.TackleByUs
                     : EventKind.TackleOther;

            var actor = kind == EventKind.TackleOnUs
                ? (tm.Success ? tm.Groups["src"].Value.Trim() : null)
                : (tm.Success ? tm.Groups["dst"].Value.Trim() : null);

            // Null when the line did not parse, and null is not "disruptor".
            // A scrambler and a disruptor are told apart by the words in the
            // line; a line we could not read tells us nothing, and guessing
            // "point" on it is the one guess that costs something - a point
            // ranks below a scram, so an unread scram would be quietly demoted
            // at the moment it matters most.
            var type = tm.Success ? tm.Groups["type"].Value : "";
            var module = type switch
            {
                "scramble" or "глушения"   => "Scrambler",
                "disruption" or "подавления" => "Disruptor",
                _ => null,
            };
            return Make(ts, ch, kind, text, 0, actor, module);
        }

        // --- Electronic warfare ---------------------------------------------------
        if (text.StartsWith("Your target locks broken", StringComparison.Ordinal))
        {
            var m = LocksBrokenRe.Match(text);
            return Make(ts, ch, EventKind.TargetLocksBroken, text, 0,
                m.Success ? m.Groups["actor"].Value : null,
                m.Success ? m.Groups["module"].Value : null);
        }

        if (color == ColJam ||
            text.StartsWith(JammedPrefixAscii, StringComparison.Ordinal) ||
            text.StartsWith(JammedPrefix, StringComparison.Ordinal))
        {
            var m = JammedRe.Match(text);
            return Make(ts, ch, EventKind.Jammed, text, 0,
                m.Success ? m.Groups["actor"].Value : null,
                m.Success ? m.Groups["module"].Value : null);
        }

        // --- Misses ---------------------------------------------------------------
        if (text.Contains(" misses you completely", StringComparison.Ordinal))
        {
            var m = MissInRe.Match(text);
            return Make(ts, ch, EventKind.MissIn, text, 0,
                m.Success ? m.Groups["actor"].Value : null,
                m.Success ? m.Groups["weapon"].Value : null);
        }

        if (text.Contains(" misses ", StringComparison.Ordinal) &&
            text.Contains(" completely", StringComparison.Ordinal))
        {
            var m = MissOutRe.Match(text);
            return Make(ts, ch, EventKind.MissOut, text, 0,
                m.Success ? m.Groups["target"].Value : null,
                m.Success ? m.Groups["weapon"].Value : null);
        }

        if (text.Contains(" промахнул", StringComparison.Ordinal))
        {
            var m = MissRuRe.Match(text);
            var mine = text.StartsWith("Ваш", StringComparison.Ordinal);

            // Ours: who was missed, and with what. Theirs: who missed - the word
            // before the verb is the attacker, as "actor" is in the English line.
            return mine
                ? Make(ts, ch, EventKind.MissOut, text, 0,
                    m.Success ? m.Groups["target"].Value : null,
                    m.Success ? m.Groups["weapon"].Value : null)
                : Make(ts, ch, EventKind.MissIn, text, 0,
                    m.Success ? m.Groups["weapon"].Value : null, null);
        }

        return Make(ts, ch, EventKind.Unknown, text);
    }

    // ---- notify: the lines a client writes when a module stops on its own ----
    //
    // Counted over a 1-in-20 sample of the two players' 85 637 gamelogs. The
    // Russian forms outnumber the English ones because that is who the players
    // are; the templates are the client's, so a name inside is whatever the
    // module is called, with the localisation hint already resolved to English
    // by StripMarkup. The "*" a Russian client appends to a module name is
    // allowed for and dropped.

    // "Your Modulated Strip Miner II has completed operations. Ship's cargo hold is full." (148 in the full corpus)
    private static readonly Regex HoldFullRe = new(
        @"^Your (?<module>.+?) has completed operations\. Ship's cargo hold is full\.?$", RegexOptions.Compiled);

    // "Modulated Strip Miner II* завершил функционирование. Ваш грузовой отсек полон." (~240 in the sample)
    private static readonly Regex HoldFullRuRe = new(
        @"^(?<module>.+?)\*?\s+завершил функционирование\. Ваш грузовой отсек полон\.?$", RegexOptions.Compiled);

    // "Strip Miner I* деактивируется, так как добываемый им ресурс обращен в пыль." (~90 in the sample)
    private static readonly Regex DepletedRuRe = new(
        @"^(?<module>.+?)\*?\s+деактивируется, так как добываемый им ресурс обращ[её]н в пыль\.?$", RegexOptions.Compiled);

    // The English form of the same line. Written the way the client phrases
    // it, with room for the two wordings that have been seen over the years;
    // the corpus has no English mining of this kind to measure against.
    private static readonly Regex DepletedRe = new(
        @"^(?:Your )?(?<module>.+?) deactivates (?:as|because) the .+? (?:it was targeting )?(?:is|has been) (?:depleted|mined out)\.?$",
        RegexOptions.Compiled);

    // "As you pass through the wormhole you realize that it collapses behind you." (50)
    private static readonly Regex CollapsedRe = new(
        @"^As you pass through the wormhole you realize that it collapses behind you\.?$", RegexOptions.Compiled);

    // "Во время прохождения через червоточину вы заметили, что она коллапсировала за вами." (120)
    private static readonly Regex CollapsedRuRe = new(
        @"^Во время прохождения через червоточину вы заметили, что она коллапсировала за вами\.?$", RegexOptions.Compiled);

    private static LogEvent? ParseNotify(DateTime ts, string ch, string text)
    {
        var dm = DecloakRe.Match(text);
        if (!dm.Success) dm = DecloakRuRe.Match(text);
        if (dm.Success)
        {
            // NOTE: EVE does not distinguish a player-caused decloak from bumping a
            // wormhole. Across the whole reference corpus this proximity message is
            // the only decloak signal that exists, so the alert names the object and
            // leaves the "who" to the player.
            return Make(ts, ch, EventKind.Decloak, text, 0, dm.Groups["object"].Value);
        }

        var hm = HoldFullRe.Match(text);
        if (!hm.Success) hm = HoldFullRuRe.Match(text);
        if (hm.Success)
            return Make(ts, ch, EventKind.HoldFull, text, 0, null, hm.Groups["module"].Value.TrimEnd('*', ' '));

        var em = DepletedRe.Match(text);
        if (!em.Success) em = DepletedRuRe.Match(text);
        if (em.Success)
            return Make(ts, ch, EventKind.Depleted, text, 0, null, em.Groups["module"].Value.TrimEnd('*', ' '));

        if (CollapsedRe.IsMatch(text) || CollapsedRuRe.IsMatch(text))
            return Make(ts, ch, EventKind.WormholeCollapsed, text);

        return null;
    }

    private static LogEvent? ParseNavigation(DateTime ts, string ch, string text)
    {
        var jm = JumpRe.Match(text);
        if (!jm.Success) jm = JumpRuRe.Match(text);
        if (jm.Success)
            return Make(ts, ch, EventKind.Jump, text, 0, jm.Groups["to"].Value);

        var um = UndockRe.Match(text);
        if (!um.Success) um = UndockRuRe.Match(text);
        if (um.Success)
            return Make(ts, ch, EventKind.Undock, text, 0, um.Groups["system"].Value);

        return null;
    }
}
