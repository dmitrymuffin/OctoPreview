using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Logs.Query;

/// <summary>
/// Editing a query as text, from controls.
///
/// The dropdowns, the date pickers and the chips all write into the same string the
/// player types in. That is deliberate: the query is the one source of truth, it is
/// what becomes a notification rule, and a picker holding a condition the query does
/// not mention would be a condition that silently disappears the moment the
/// expression is saved.
/// </summary>
public static class QueryEdit
{
    /// <summary>Value of the first term naming this field, unquoted, or null.</summary>
    public static string? GetField(string query, string field, bool negated = false)
    {
        var raw = GetRawField(query, field, negated);
        return raw is null ? null : raw.Trim('"');
    }

    /// <summary>
    /// The value exactly as written, quotes and all. A comma list has to be read
    /// this way - stripping the outer quotes off `"New Caldari",Jita` would leave a
    /// string nothing can split correctly.
    /// </summary>
    public static string? GetRawField(string query, string field, bool negated = false)
    {
        foreach (var term in Terms(query))
            if (term.Negated == negated && term.Name.Equals(field, StringComparison.OrdinalIgnoreCase))
                return term.Value;

        return null;
    }

    /// <summary>
    /// Replaces every term naming this field with one carrying the new value, or
    /// removes them all when the value is null.
    /// </summary>
    public static string SetField(string query, string field, string? value,
                                 bool quote = false, bool negated = false)
    {
        var cuts = Terms(query)
            .Where(t => t.Negated == negated && t.Name.Equals(field, StringComparison.OrdinalIgnoreCase))
            .Select(t => (t.Start, t.End))
            .ToList();

        var trimmed = Remove(query, cuts);
        if (string.IsNullOrEmpty(value)) return trimmed;

        var sign = negated ? "-" : "";
        var written = quote ? $"{sign}{field}:\"{value}\"" : $"{sign}{field}:{value}";
        return trimmed.Length == 0 ? written : trimmed + " " + written;
    }

    /// <summary>Whether a comma-separated field already lists this value.</summary>
    public static bool HasFieldValue(string query, string field, string value, bool negated = false)
    {
        var current = GetField(query, field, negated);
        if (current is null) return false;

        foreach (var part in current.Split(','))
            if (part.Trim().Equals(value, StringComparison.OrdinalIgnoreCase)) return true;

        return false;
    }

    /// <summary>
    /// Adds or removes one value inside a comma-separated field, leaving the rest
    /// of it alone. This is what a quick filter toggles: kind:damage-in becomes
    /// kind:damage-in,decloak rather than a second kind: term, because two terms
    /// would mean AND and match nothing.
    /// </summary>
    public static string ToggleFieldValue(string query, string field, string value, bool negated = false)
    {
        // A value cannot be both wanted and unwanted, so switching one side on
        // takes it off the other.
        query = DropFieldValue(query, field, value, !negated);

        var parts = Values(query, field, negated);
        var at = parts.FindIndex(x => x.Equals(value, StringComparison.OrdinalIgnoreCase));

        if (at >= 0) parts.RemoveAt(at);
        else parts.Add(value);

        return SetField(query, field, parts.Count == 0 ? null : string.Join(',', parts),
                        quote: false, negated: negated);
    }

    /// <summary>Takes one value out of a field, leaving the rest of it alone.</summary>
    public static string DropFieldValue(string query, string field, string value, bool negated)
    {
        var parts = Values(query, field, negated);
        var at = parts.FindIndex(x => x.Equals(value, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return query;

        parts.RemoveAt(at);
        return SetField(query, field, parts.Count == 0 ? null : string.Join(',', parts),
                        quote: false, negated: negated);
    }

    private static List<string> Values(string query, string field, bool negated)
    {
        var current = GetField(query, field, negated);
        return current is null
            ? new List<string>()
            : current.Split(',', StringSplitOptions.RemoveEmptyEntries)
                     .Select(x => x.Trim())
                     .Where(x => x.Length > 0)
                     .ToList();
    }

    // ---- internals ---------------------------------------------------------

    /// <summary>
    /// Every field term, as name plus the span covering "name:value" whole.
    ///
    /// Rebuilt from the tokens rather than found by string search, so that a
    /// character called "Sys Admin" inside a quoted value can never be mistaken for
    /// a sys: term.
    /// </summary>
    private static List<(string Name, int Start, int End, string Value, bool Negated)> Terms(string query)
    {
        var tokens = QueryLanguage.Tokenize(query);
        var terms = new List<(string, int, int, string, bool)>();

        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Role is not (TokenRole.Field or TokenRole.UnknownField)) continue;

            var name = query.Substring(token.Start, token.Length);
            var end = token.Start + token.Length;
            var value = "";

            // field, then ':', then an optional comparison, then the value.
            for (int j = i + 1; j < tokens.Count && j <= i + 3; j++)
            {
                if (tokens[j].Role is TokenRole.Operator)
                {
                    end = tokens[j].Start + tokens[j].Length;
                    continue;
                }
                if (tokens[j].Role is TokenRole.Value)
                {
                    value = query.Substring(tokens[j].Start, tokens[j].Length);
                    end = tokens[j].Start + tokens[j].Length;
                }
                break;
            }

            // A leading minus belongs to the term, or removing it would leave a
            // dangling "-" that negates whatever the player types next.
            var start = token.Start;
            var negated = start > 0 && query[start - 1] == '-';
            if (negated) start--;

            terms.Add((name, start, end, value, negated));
        }

        return terms;
    }

    private static string Remove(string query, List<(int Start, int End)> cuts)
    {
        if (cuts.Count == 0) return query.Trim();

        var kept = new System.Text.StringBuilder(query.Length);
        var ordered = cuts.OrderBy(c => c.Start).ToList();
        var cursor = 0;

        foreach (var (start, end) in ordered)
        {
            if (start < cursor) continue;              // overlapping, already gone
            kept.Append(query, cursor, start - cursor);
            cursor = end;
        }
        kept.Append(query, cursor, query.Length - cursor);

        // Collapse the gap the removal left behind.
        return string.Join(' ', kept.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
