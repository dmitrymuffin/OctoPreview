using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using OctoPreview.Logs.Index;

namespace OctoPreview.Logs.Query;

/// <summary>One predicate over one indexed line.</summary>
public interface IQueryNode
{
    bool Match(LogIndex index, int record);
}

public sealed class CompiledQuery
{
    public IQueryNode Root { get; }
    public string Source { get; }

    public CompiledQuery(IQueryNode root, string source) { Root = root; Source = source; }

    public bool Match(LogIndex index, int record) => Root.Match(index, record);
}

public sealed class MatchAllNode : IQueryNode
{
    public static readonly MatchAllNode Instance = new();
    public bool Match(LogIndex index, int record) => true;
}

public sealed class NeverNode : IQueryNode
{
    public static readonly NeverNode Instance = new();
    public bool Match(LogIndex index, int record) => false;
}

public sealed class AndNode : IQueryNode
{
    private readonly IQueryNode _a, _b;
    public AndNode(IQueryNode a, IQueryNode b) { _a = a; _b = b; }
    public bool Match(LogIndex index, int record) => _a.Match(index, record) && _b.Match(index, record);
}

public sealed class OrNode : IQueryNode
{
    private readonly IQueryNode _a, _b;
    public OrNode(IQueryNode a, IQueryNode b) { _a = a; _b = b; }
    public bool Match(LogIndex index, int record) => _a.Match(index, record) || _b.Match(index, record);
}

public sealed class NotNode : IQueryNode
{
    private readonly IQueryNode _inner;
    public NotNode(IQueryNode inner) { _inner = inner; }
    public bool Match(LogIndex index, int record) => !_inner.Match(index, record);
}

/// <summary>Kinds as a bit set, so "tackle" costs one shift and one and.</summary>
public sealed class KindNode : IQueryNode
{
    private readonly ulong _mask;

    public KindNode(IReadOnlyList<RecordKind> kinds)
    {
        foreach (var k in kinds) _mask |= 1UL << (int)k;
    }

    public bool Match(LogIndex index, int record) =>
        (_mask & (1UL << (int)index.Records[record].Kind)) != 0;
}

public sealed class TimeNode : IQueryNode
{
    private readonly long _from, _to;
    public TimeNode(DateTime from, DateTime to) { _from = from.Ticks; _to = to.Ticks; }

    public bool Match(LogIndex index, int record)
    {
        var t = index.Records[record].Ticks;
        return t >= _from && t < _to;
    }
}

/// <summary>Everything at or after a moment. Half of the time slice.</summary>
public sealed class SinceNode : IQueryNode
{
    private readonly long _from;
    public SinceNode(DateTime from) { _from = from.Ticks; }
    public bool Match(LogIndex index, int record) => index.Records[record].Ticks >= _from;
}

/// <summary>Everything strictly before a moment. The other half.</summary>
public sealed class UntilNode : IQueryNode
{
    private readonly long _to;
    public UntilNode(DateTime to) { _to = to.Ticks; }
    public bool Match(LogIndex index, int record) => index.Records[record].Ticks < _to;
}

/// <summary>dmg:&gt;500, dmg:1240, dmg:&lt;=100.</summary>
public sealed class AmountNode : IQueryNode
{
    private readonly int _value;
    private readonly string _op;

    public AmountNode(string op, string value)
    {
        _op = op.Length == 0 ? "=" : op;
        int.TryParse(value.Replace(" ", "").Replace(",", ""), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out _value);
    }

    public bool Match(LogIndex index, int record)
    {
        var a = index.Records[record].Amount;
        return _op switch
        {
            ">"  => a > _value,
            ">=" => a >= _value,
            "<"  => a < _value,
            "<=" => a <= _value,
            "!=" => a != _value,
            _    => a == _value,
        };
    }
}

/// <summary>
/// A field that names something: char, who, mod, sys, ch, q.
///
/// The fragment is resolved against the name table once, at compile time, into a
/// set of ids. After that the filter never touches a string again - which is the
/// difference between a search that keeps up with typing and one that does not.
/// </summary>
public sealed class NameNode : IQueryNode
{
    private readonly QueryField _field;
    private readonly HashSet<int> _ids;

    public NameNode(LogIndex index, QueryField field, string value, bool exact)
    {
        _field = field;
        if (exact)
        {
            _ids = new HashSet<int>();
            var id = index.Names.Find(value);
            if (id != 0) _ids.Add(id);
        }
        else
        {
            _ids = index.Names.FindAll(value);
        }
    }

    public bool Match(LogIndex index, int record)
    {
        ref var r = ref index.Records[record];
        return _field switch
        {
            QueryField.Character => _ids.Contains(r.CharacterId),
            QueryField.Actor     => _ids.Contains(r.ActorId),
            QueryField.Subject   => _ids.Contains(r.SubjectId),
            QueryField.System    => _ids.Contains(r.SystemId),
            QueryField.Channel   => _ids.Contains(r.ChannelId),
            QueryField.Quality   => _ids.Contains(r.QualityId),
            _ => false,
        };
    }
}

/// <summary>
/// A bare word. Tries the name tables first and the line text second.
///
/// The order matters for speed, not just semantics: most searches are for a pilot,
/// a ship or a module, and those resolve to integer set lookups. Only the words
/// that name nothing fall through to scanning UTF-8, and then only for the records
/// that survived every other predicate in the query.
/// </summary>
public sealed class FreeTextNode : IQueryNode
{
    private readonly HashSet<int> _ids;
    private readonly byte[] _needle;
    private readonly string _word;
    private readonly bool _namesToo;
    private readonly bool _ascii;

    public FreeTextNode(LogIndex index, string word, bool exact, bool namesToo)
    {
        _word = word;
        _namesToo = namesToo;
        _ids = namesToo
            ? (exact ? Single(index, word) : index.Names.FindAll(word))
            : new HashSet<int>();

        var lower = word.ToLowerInvariant();
        _needle = Encoding.UTF8.GetBytes(lower);
        _ascii = true;
        foreach (var b in _needle) if (b >= 0x80) { _ascii = false; break; }
    }

    private static HashSet<int> Single(LogIndex index, string word)
    {
        var set = new HashSet<int>();
        var id = index.Names.Find(word);
        if (id != 0) set.Add(id);
        return set;
    }

    public bool Match(LogIndex index, int record)
    {
        ref var r = ref index.Records[record];

        if (_namesToo && _ids.Count > 0 &&
            (_ids.Contains(r.CharacterId) || _ids.Contains(r.ActorId) ||
             _ids.Contains(r.SubjectId)   || _ids.Contains(r.SystemId) ||
             _ids.Contains(r.ChannelId)))
            return true;

        if (r.TextLength == 0) return false;

        var hay = new ReadOnlySpan<byte>(index.Text, r.TextOffset, r.TextLength);
        return _ascii
            ? ContainsAsciiFolded(hay, _needle)
            : Encoding.UTF8.GetString(hay).Contains(_word, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Case-insensitive substring over raw UTF-8, for an all-ASCII needle.
    ///
    /// Folding only the ASCII range is correct here rather than merely convenient:
    /// a multi-byte UTF-8 sequence never contains a byte below 0x80, so an ASCII
    /// needle can never match half of a Cyrillic character by accident.
    /// </summary>
    private static bool ContainsAsciiFolded(ReadOnlySpan<byte> hay, ReadOnlySpan<byte> needleLower)
    {
        if (needleLower.Length == 0) return true;
        if (hay.Length < needleLower.Length) return false;

        byte first = needleLower[0];
        byte firstUpper = (byte)(first is >= (byte)'a' and <= (byte)'z' ? first - 32 : first);
        int last = hay.Length - needleLower.Length;

        for (int i = 0; i <= last; i++)
        {
            var c = hay[i];
            if (c != first && c != firstUpper) continue;

            int j = 1;
            for (; j < needleLower.Length; j++)
            {
                var h = hay[i + j];
                if (h is >= (byte)'A' and <= (byte)'Z') h += 32;
                if (h != needleLower[j]) break;
            }
            if (j == needleLower.Length) return true;
        }
        return false;
    }
}
