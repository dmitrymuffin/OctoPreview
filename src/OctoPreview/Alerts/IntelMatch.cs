using System;
using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Alerts;

/// <summary>
/// Whether a line of chat names one of the player's systems. Pure text: the
/// list is the player's own, typed by hand, and a system is named when the
/// message holds it as a whole word, whatever the case - "ro-0pz", "RO-0PZ,",
/// "RO-0PZ*" are the system and "RO-0PZX" is not.
///
/// A word here is letters, digits and the hyphen: that is every nullsec
/// name, and the names the list is for (owner 15.12: for nullsec, as simple
/// as it can be, in English). A name of several words is not found, and the
/// page says how the list is typed.
///
/// People type in a hurry, so a near spelling counts too (owner 15.12,
/// "даже без дефисов и похожие"), unless the rule says exact only: the
/// hyphen left out or typed as a space ("RO0PZ", "RO 0PZ"), a look-alike
/// sign (O for 0, I or L for 1), or one slip - a wrong, missing or extra
/// sign, or two neighbours swapped. A slip is forgiven only in a name of
/// <see cref="SlipFrom"/> signs or more: in a shorter one a single sign is
/// too much of the name. The exact spelling is looked for first, in the whole
/// message, so a system that is on the list is never taken for its neighbour.
/// </summary>
public static class IntelMatch
{
    /// <summary>The words that say a system is empty rather than that somebody is in it.</summary>
    private static readonly string[] ClearWords = { "clr", "clear" };

    /// <summary>The list as typed - commas, spaces, new lines - into names: upper case, each once, in the order given.</summary>
    public static List<string> Parse(string typed) =>
        Words(typed).Select(w => w.ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The list back into what the field shows.</summary>
    public static string Show(IEnumerable<string>? systems) => systems is null ? "" : string.Join(" ", systems);

    /// <summary>How many letters and digits a name must have for one slip in it to be forgiven. Every nullsec name has five.</summary>
    public const int SlipFrom = 5;

    /// <summary>The first system of the list the message names, as the list has it, or null.</summary>
    public static string? SystemIn(string message, IReadOnlyCollection<string>? systems, bool near = true) =>
        Find(message, systems, near)?.System;

    /// <summary>
    /// The system the message names, as the list has it, and how the message
    /// wrote it - the same thing unless the spelling was only near.
    /// </summary>
    public static (string System, string Written)? Find(string message, IReadOnlyCollection<string>? systems, bool near = true)
    {
        if (systems is null || systems.Count == 0) return null;

        var words = Words(message).ToList();
        foreach (var word in words)
            foreach (var system in systems)
                if (string.Equals(word, system, StringComparison.OrdinalIgnoreCase)) return (system, word);
        if (!near) return null;

        var listed = systems.Select(s => (Name: s, Signs: Signs(s))).Where(s => s.Signs.Length > 0).ToList();
        var written = words.Select(Signs).ToList();

        // The hyphen left out, or a look-alike sign.
        for (var i = 0; i < words.Count; i++)
            foreach (var system in listed)
                if (written[i] == system.Signs) return (system.Name, words[i]);

        // The hyphen typed as a space: two words that are the name together.
        for (var i = 0; i + 1 < words.Count; i++)
            foreach (var system in listed)
                if (written[i] + written[i + 1] == system.Signs) return (system.Name, words[i] + " " + words[i + 1]);

        // One slip.
        for (var i = 0; i < words.Count; i++)
            foreach (var system in listed)
                if (system.Signs.Length >= SlipFrom && OneSlip(written[i], system.Signs)) return (system.Name, words[i]);

        return null;
    }

    /// <summary>A name down to what is compared: letters and digits, upper case, look-alikes as one sign.</summary>
    private static string Signs(string name)
    {
        var signs = new System.Text.StringBuilder(name.Length);
        foreach (var c in name)
        {
            if (!char.IsLetterOrDigit(c)) continue;
            var upper = char.ToUpperInvariant(c);
            signs.Append(upper switch { 'O' => '0', 'I' or 'L' => '1', _ => upper });
        }
        return signs.ToString();
    }

    /// <summary>Whether two spellings are one slip apart: a wrong sign, a missing or extra one, or two neighbours swapped.</summary>
    private static bool OneSlip(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return false;

        if (a.Length == b.Length)
        {
            var first = -1;
            var second = -1;
            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] == b[i]) continue;
                if (first < 0) first = i;
                else if (second < 0) second = i;
                else return false;
            }
            if (first < 0) return false;                         // the same: not a slip, and found earlier
            if (second < 0) return true;                         // one wrong sign
            return second == first + 1 && a[first] == b[second] && a[second] == b[first];
        }

        var (shorter, longer) = a.Length < b.Length ? (a, b) : (b, a);
        var skipped = false;
        for (int i = 0, j = 0; i < shorter.Length; j++)
        {
            if (j >= longer.Length) return false;
            if (shorter[i] == longer[j]) { i++; continue; }
            if (skipped) return false;
            skipped = true;
        }
        return true;
    }

    /// <summary>Whether the message says "clear" in one of the ways an intel channel does.</summary>
    public static bool SaysClear(string message)
    {
        foreach (var word in Words(message))
            foreach (var clear in ClearWords)
                if (string.Equals(word, clear, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static IEnumerable<string> Words(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var inside = i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '-');
            if (inside)
            {
                if (start < 0) start = i;
                continue;
            }

            if (start >= 0)
            {
                var word = text[start..i].Trim('-');
                if (word.Length > 0) yield return word;
                start = -1;
            }
        }
    }
}
