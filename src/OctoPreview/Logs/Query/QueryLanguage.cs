using System;
using System.Collections.Generic;
using System.Globalization;
using OctoPreview.Logs.Index;

namespace OctoPreview.Logs.Query;

/// <summary>What a stretch of the query string is, so the editor can colour it.</summary>
public enum TokenRole
{
    Text,
    Field,
    Value,
    Operator,
    Negation,
    Time,
    Bracket,

    /// <summary>A field nobody knows. Coloured as a mistake, but still searched as text.</summary>
    UnknownField,
}

public readonly record struct QueryToken(int Start, int Length, TokenRole Role);

/// <summary>The slots a query can name.</summary>
public enum QueryField
{
    None,
    Character,
    Kind,
    Actor,
    Subject,
    System,
    Channel,
    Quality,
    Amount,
    Text,

    /// <summary>Everything at or after a moment.</summary>
    Since,

    /// <summary>Everything strictly before a moment.</summary>
    Until,
}

/// <summary>
/// The little language behind both the filter and the notification rules.
///
/// The whole design rests on one rule: <b>bare text must always work</b>. Everything
/// else - fields, comparisons, negation, time - is optional sugar a player can pick
/// up from the autocomplete and never has to memorise. A search box that demands
/// correct syntax before it returns anything is a box nobody opens twice.
///
/// Two conventions worth knowing:
///  * a bare value is a <i>contains</i> match, a "quoted value" is exact;
///  * a bare word with no field searches the name tables first and the line text
///    second, so typing a pilot's name finds their lines without naming a field.
/// </summary>
public static class QueryLanguage
{
    private static readonly Dictionary<string, QueryField> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["char"] = QueryField.Character, ["перс"] = QueryField.Character, ["чар"] = QueryField.Character,
        ["kind"] = QueryField.Kind,      ["тип"]  = QueryField.Kind,
        ["who"]  = QueryField.Actor,     ["кто"]  = QueryField.Actor,
        ["mod"]  = QueryField.Subject,   ["модуль"] = QueryField.Subject, ["мод"] = QueryField.Subject,
        ["sys"]  = QueryField.System,    ["система"] = QueryField.System, ["сис"] = QueryField.System,
        ["ch"]   = QueryField.Channel,   ["канал"] = QueryField.Channel,
        ["q"]    = QueryField.Quality,   ["качество"] = QueryField.Quality,
        ["dmg"]  = QueryField.Amount,    ["урон"] = QueryField.Amount, ["amount"] = QueryField.Amount,
        ["text"] = QueryField.Text,      ["текст"] = QueryField.Text,
        ["since"] = QueryField.Since,    ["с"]   = QueryField.Since,
        ["until"] = QueryField.Until,    ["по"]  = QueryField.Until,
    };

    /// <summary>Umbrella names for the kinds, so "tackle" covers all three flavours.</summary>
    private static readonly Dictionary<string, RecordKind[]> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["damage"]       = new[] { RecordKind.DamageIn, RecordKind.DamageOut },
        ["damage-in"]    = new[] { RecordKind.DamageIn },
        ["damage-out"]   = new[] { RecordKind.DamageOut },
        ["miss"]         = new[] { RecordKind.MissIn, RecordKind.MissOut },
        ["tackle"]       = new[] { RecordKind.TackleOnUs, RecordKind.TackleByUs, RecordKind.TackleOther },
        ["tackle-on-us"] = new[] { RecordKind.TackleOnUs },
        ["tackle-by-us"] = new[] { RecordKind.TackleByUs },
        ["cap"]          = new[] { RecordKind.CapDrainedFromUs, RecordKind.CapDrainedByUs },
        ["neut-in"]      = new[] { RecordKind.CapDrainedFromUs },
        ["neut-out"]     = new[] { RecordKind.CapDrainedByUs },
        ["rep"]          = new[] { RecordKind.RemoteRepairReceived, RecordKind.RemoteRepairGiven },
        ["rep-in"]       = new[] { RecordKind.RemoteRepairReceived },
        ["rep-out"]      = new[] { RecordKind.RemoteRepairGiven },
        ["cap-chain"]    = new[] { RecordKind.CapTransferReceived, RecordKind.CapTransferGiven },
        ["cap-in"]       = new[] { RecordKind.CapTransferReceived },
        ["cap-out"]      = new[] { RecordKind.CapTransferGiven },
        ["jam"]          = new[] { RecordKind.Jammed, RecordKind.JamByUs },
        ["jam-in"]       = new[] { RecordKind.Jammed },
        ["jam-out"]      = new[] { RecordKind.JamByUs },
        ["decloak"]      = new[] { RecordKind.Decloak },
        ["jump"]         = new[] { RecordKind.Jump },
        ["undock"]       = new[] { RecordKind.Undock },
        ["disconnect"]   = new[] { RecordKind.Disconnect },
        ["mining"]       = new[] { RecordKind.Mining },
        ["bounty"]       = new[] { RecordKind.Bounty },
        ["salvage"]      = new[] { RecordKind.Salvage },
        ["chat"]         = new[] { RecordKind.Chat },
        ["fleet-warp"]   = new[] { RecordKind.FleetWarp },
        ["burst"]        = new[] { RecordKind.CommandBurst },
        ["compression"]  = new[] { RecordKind.Compression },
        ["trade"]        = new[] { RecordKind.Trade },
        ["clone-jump"]   = new[] { RecordKind.CloneJump },
        ["autopilot"]    = new[] { RecordKind.Autopilot },
        ["target-lost"]  = new[] { RecordKind.TargetLost },
        ["reload"]       = new[] { RecordKind.Reload },
        ["hole-collapse"] = new[] { RecordKind.WormholeCollapse },
        ["industry"]     = new[] { RecordKind.Mining, RecordKind.Compression, RecordKind.Salvage,
                                   RecordKind.Bounty },
        ["system"]       = new[] { RecordKind.ChatSystem, RecordKind.SystemChange },
        ["move"]         = new[] { RecordKind.Jump, RecordKind.Undock, RecordKind.SystemChange,
                                   RecordKind.CloneJump, RecordKind.Autopilot,
                                   RecordKind.FleetWarp, RecordKind.WormholeCollapse },
    };

    public static bool IsField(string name) => Fields.ContainsKey(name);

    // ---- tokenising --------------------------------------------------------

    /// <summary>
    /// Splits the query for colouring. Never throws and never rejects: half-typed
    /// input has to look sane, because that is what the player is looking at most
    /// of the time.
    /// </summary>
    public static List<QueryToken> Tokenize(string query)
    {
        var tokens = new List<QueryToken>();
        int i = 0;

        while (i < query.Length)
        {
            char c = query[i];

            if (char.IsWhiteSpace(c)) { i++; continue; }

            if (c is '(' or ')')
            {
                tokens.Add(new QueryToken(i, 1, TokenRole.Bracket));
                i++;
                continue;
            }

            if (c == '|')
            {
                tokens.Add(new QueryToken(i, 1, TokenRole.Operator));
                i++;
                continue;
            }

            if (c == '-' && i + 1 < query.Length && !char.IsWhiteSpace(query[i + 1]))
            {
                tokens.Add(new QueryToken(i, 1, TokenRole.Negation));
                i++;
                continue;
            }

            if (c == '@')
            {
                int s = i++;
                while (i < query.Length && !char.IsWhiteSpace(query[i]) && query[i] != ')') i++;
                tokens.Add(new QueryToken(s, i - s, TokenRole.Time));
                continue;
            }

            int start = i;
            while (i < query.Length && !char.IsWhiteSpace(query[i])
                   && query[i] is not ('(' or ')' or '|' or ':')) i++;

            if (i < query.Length && query[i] == ':')
            {
                var name = query[start..i];
                tokens.Add(new QueryToken(start, i - start,
                    IsField(name) ? TokenRole.Field : TokenRole.UnknownField));
                tokens.Add(new QueryToken(i, 1, TokenRole.Operator));
                i++;

                int opStart = i;
                while (i < query.Length && query[i] is '>' or '<' or '=' or '!') i++;
                if (i > opStart) tokens.Add(new QueryToken(opStart, i - opStart, TokenRole.Operator));

                int vs = i;
                i = EndOfValue(query, i);
                if (i > vs) tokens.Add(new QueryToken(vs, i - vs, TokenRole.Value));
                continue;
            }

            if (query[start] == '"')
            {
                i = start + 1;
                while (i < query.Length && query[i] != '"') i++;
                if (i < query.Length) i++;
            }

            tokens.Add(new QueryToken(start, i - start, TokenRole.Text));
        }

        return tokens;
    }

    /// <summary>
    /// Where a value ends.
    ///
    /// A value is a run of bare and quoted pieces: sys:"New Caldari",Jita is one
    /// value, not two. Quotes exist precisely because EVE names contain spaces, and
    /// stopping at the closing quote would leave everything after the comma dangling
    /// outside the term.
    /// </summary>
    private static int EndOfValue(string query, int at)
    {
        while (at < query.Length && !char.IsWhiteSpace(query[at])
               && query[at] is not ('(' or ')' or '|'))
        {
            if (query[at] != '"') { at++; continue; }

            at++;
            while (at < query.Length && query[at] != '"') at++;
            if (at < query.Length) at++;
        }
        return at;
    }

    /// <summary>
    /// Splits a value on the commas that are not inside quotes, and says of each
    /// piece whether it was quoted - which is what tells a contains match from an
    /// exact one.
    /// </summary>
    public static List<(string Value, bool Exact)> SplitValues(string raw)
    {
        var parts = new List<(string, bool)>();
        var piece = new System.Text.StringBuilder();
        var quoted = false;
        var sawQuote = false;

        void Flush()
        {
            var text = piece.ToString().Trim();
            if (text.Length > 0) parts.Add((text, sawQuote));
            piece.Clear();
            sawQuote = false;
        }

        foreach (var c in raw)
        {
            if (c == '"') { quoted = !quoted; sawQuote = true; continue; }
            if (c == ',' && !quoted) { Flush(); continue; }
            piece.Append(c);
        }
        Flush();

        return parts;
    }

    // ---- parsing -----------------------------------------------------------

    /// <summary>Parses and compiles against one index. Never throws.</summary>
    public static CompiledQuery Compile(string query, LogIndex index)
    {
        var node = new Parser(query, index).ParseExpression();
        return new CompiledQuery(node ?? MatchAllNode.Instance, query);
    }

    private sealed class Parser
    {
        private readonly string _q;
        private readonly LogIndex _ix;
        private int _i;

        public Parser(string q, LogIndex ix) { _q = q; _ix = ix; }

        private void SkipSpace() { while (_i < _q.Length && char.IsWhiteSpace(_q[_i])) _i++; }

        public IQueryNode? ParseExpression()
        {
            var left = ParseAnd();
            while (true)
            {
                SkipSpace();
                if (_i >= _q.Length || _q[_i] != '|') break;

                _i++;
                var right = ParseAnd();
                if (left is null) { left = right; continue; }
                if (right is not null) left = new OrNode(left, right);
            }
            return left;
        }

        private IQueryNode? ParseAnd()
        {
            IQueryNode? left = null;
            while (true)
            {
                SkipSpace();
                if (_i >= _q.Length || _q[_i] is '|' or ')') break;

                int before = _i;
                var term = ParseUnary();
                if (_i == before) { _i++; continue; }        // never spin on junk
                if (term is null) continue;

                left = left is null ? term : new AndNode(left, term);
            }
            return left;
        }

        private IQueryNode? ParseUnary()
        {
            SkipSpace();
            if (_i >= _q.Length) return null;

            if (_q[_i] == '-' && _i + 1 < _q.Length && !char.IsWhiteSpace(_q[_i + 1]))
            {
                _i++;
                var inner = ParseUnary();
                return inner is null ? null : new NotNode(inner);
            }

            if (_q[_i] == '(')
            {
                _i++;
                var inner = ParseExpression();
                SkipSpace();
                if (_i < _q.Length && _q[_i] == ')') _i++;
                return inner;
            }

            if (_q[_i] == '@') return ParseTime();

            int start = _i;
            while (_i < _q.Length && !char.IsWhiteSpace(_q[_i])
                   && _q[_i] is not ('(' or ')' or '|' or ':')) _i++;

            if (_i < _q.Length && _q[_i] == ':')
            {
                var name = _q[start.._i];
                _i++;
                var (value, quoted, op) = ReadValue();
                return BuildField(name, value, quoted, op);
            }

            _i = start;
            var (word, exact, _) = ReadValue();
            return word.Length == 0 ? null : new FreeTextNode(_ix, word, exact, namesToo: true);
        }

        private (string Value, bool Quoted, string Op) ReadValue()
        {
            var op = "";
            int opStart = _i;
            while (_i < _q.Length && _q[_i] is '>' or '<' or '=' or '!') _i++;
            if (_i > opStart) op = _q[opStart.._i];

            int start = _i;
            _i = EndOfValue(_q, _i);
            var raw = _q[start.._i];

            // "quoted" here means the value as a whole was one quoted string, which
            // is the only case where the caller should skip splitting.
            var whole = raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"'
                        && raw.IndexOf('"', 1) == raw.Length - 1;

            return (whole ? raw[1..^1] : raw, whole, op);
        }

        private IQueryNode? BuildField(string name, string value, bool quoted, string op)
        {
            if (value.Length == 0) return null;

            if (!Fields.TryGetValue(name, out var field))
                return new FreeTextNode(_ix, name + ":" + value, exact: false, namesToo: true);

            return field switch
            {
                QueryField.Since  => BuildMoment(value, since: true),
                QueryField.Until  => BuildMoment(value, since: false),
                QueryField.Amount => new AmountNode(op, value),
                QueryField.Kind   => AnyOf(value, quoted, (part, _) => BuildKind(part)),
                QueryField.Text   => new FreeTextNode(_ix, value, quoted, namesToo: false),
                _                 => AnyOf(value, quoted, (part, exact) => new NameNode(_ix, field, part, exact)),
            };
        }

        /// <summary>
        /// A comma in a value means "any of these".
        ///
        /// Two separate terms would be an AND, and nothing is ever damage-in AND
        /// decloak at the same time - so two quick filters switched on together
        /// would silently answer nothing. Commas are also how the result reads back:
        /// kind:damage-in,decloak says what it does.
        /// </summary>
        private static IQueryNode? AnyOf(string value, bool quoted, Func<string, bool, IQueryNode?> build)
        {
            // A value that is one quoted string is taken whole - a channel really
            // can be called "a,b".
            if (quoted) return build(value, true);

            IQueryNode? any = null;
            foreach (var (part, exact) in SplitValues(value))
            {
                var node = build(part, exact);
                if (node is null) continue;
                any = any is null ? node : new OrNode(any, node);
            }
            return any;
        }

        private static IQueryNode? BuildMoment(string value, bool since)
        {
            var moment = ParseMoment(value);
            if (moment is null) return null;        // half-typed date: ignore, do not reject

            return since ? new SinceNode(moment.Value) : new UntilNode(moment.Value);
        }

        private static IQueryNode? BuildKind(string value)
        {
            var normalised = value.Replace('_', '-');
            if (Kinds.TryGetValue(normalised, out var list)) return new KindNode(list);

            // Fall back to the enum's own spelling, so kind:RemoteRepairGiven works.
            if (Enum.TryParse<RecordKind>(normalised.Replace("-", ""), ignoreCase: true, out var one))
                return new KindNode(new[] { one });

            return NeverNode.Instance;
        }

        private IQueryNode? ParseTime()
        {
            int start = _i;
            _i++;
            while (_i < _q.Length && !char.IsWhiteSpace(_q[_i]) && _q[_i] != ')') _i++;

            var range = ParseTimeSpec(_q[(start + 1).._i]);
            return range is null ? null : new TimeNode(range.Value.From, range.Value.To);
        }
    }

    /// <summary>
    /// A moment for since: and until:. The pickers write the long form; the short
    /// ones exist so it stays typeable.
    /// </summary>
    public static DateTime? ParseMoment(string value)
    {
        string[] formats =
        {
            "yyyy.MM.ddTHH:mm:ss", "yyyy.MM.ddTHH:mm", "yyyy.MM.dd",
            "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd",
        };

        if (DateTime.TryParseExact(value, formats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var moment))
            return moment;

        // A bare time means today, which is what anyone typing "since:20:00" means.
        if (DateTime.TryParseExact(value, new[] { "HH:mm", "H:mm" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock))
            return DateTime.UtcNow.Date + clock.TimeOfDay;   // the logs' clock, as everywhere a record is compared

        return null;
    }

    /// <summary>The form the pickers write, and the one ParseMoment reads back.</summary>
    public static string FormatMoment(DateTime moment) =>
        moment.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture) + "T" +
        moment.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// "@today", "@7d", "@36h", "@2026.08.20", "@2026.08". Anything else is ignored
    /// rather than treated as an error - a half-typed date is a normal thing to see.
    /// </summary>
    public static (DateTime From, DateTime To)? ParseTimeSpec(string spec)
    {
        if (spec.Length == 0) return null;

        // The clock the records are stamped by. On the local one "@2h" east of
        // Greenwich began in the future and found nothing.
        var now = DateTime.UtcNow;

        if (spec.Equals("today", StringComparison.OrdinalIgnoreCase) ||
            spec.Equals("сегодня", StringComparison.OrdinalIgnoreCase))
            return (now.Date, now.Date.AddDays(1));

        if (spec.Equals("yesterday", StringComparison.OrdinalIgnoreCase) ||
            spec.Equals("вчера", StringComparison.OrdinalIgnoreCase))
            return (now.Date.AddDays(-1), now.Date);

        var last = char.ToLowerInvariant(spec[^1]);
        if (last is 'd' or 'h' or 'm' or 'д' or 'ч' or 'м'
            && int.TryParse(spec[..^1], out var n) && n is > 0 and <= 100_000)
        {
            var span = last switch
            {
                'd' or 'д' => TimeSpan.FromDays(n),
                'h' or 'ч' => TimeSpan.FromHours(n),
                _          => TimeSpan.FromMinutes(n),
            };
            return (now - span, now.AddDays(1));
        }

        if (DateTime.TryParseExact(spec, "yyyy.MM.dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day))
            return (day, day.AddDays(1));

        if (DateTime.TryParseExact(spec, "yyyy.MM", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var month))
            return (month, month.AddMonths(1));

        return null;
    }
}
