using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The search as tags: every term of the query the player added - a pilot, a
/// system, a word, "not this" - is a tag with a cross, and the field at the end
/// takes the next, offering pilots and systems as it is typed. The kinds of
/// event stay the switches they are, and the dates belong to the period above.
///
/// It is another face of the same query string the switches already edit, so
/// nothing new is stored: the tags are read from the query, a cross takes its
/// term out of it, and Enter puts a term in. The query language - char:, sys: -
/// is still there under "Advanced search" for whoever wants to type it.
/// </summary>
public sealed partial class LogToolPanel
{
    private readonly WrapPanel _tagBar = new();
    private readonly SuggestBox _tagInput = new(L.T("TagHint"), L.T("TagField"), 220);

    /// <summary>The fields a tag never shows: the switches own kind:, the period owns the dates.</summary>
    private static readonly HashSet<string> NotTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "kind", "тип", "since", "с", "until", "по",
    };

    private static readonly Dictionary<string, string> TagFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["char"] = "TagPilot", ["перс"] = "TagPilot", ["чар"] = "TagPilot",
        ["sys"] = "TagSystem", ["система"] = "TagSystem", ["сис"] = "TagSystem",
        ["who"] = "TagWho", ["кто"] = "TagWho",
        ["mod"] = "TagModule", ["модуль"] = "TagModule", ["мод"] = "TagModule",
        ["ch"] = "TagChannel", ["канал"] = "TagChannel",
        ["dmg"] = "TagAmount", ["урон"] = "TagAmount", ["amount"] = "TagAmount",
        ["text"] = "TagText", ["текст"] = "TagText",
    };

    private UIElement BuildTagRow()
    {
        _tagInput.Margin = new Thickness(2, 2, 2, 2);
        _tagInput.Source = TagSuggestions;
        _tagInput.Committed += () =>
        {
            var typed = _tagInput.Text.Trim();
            if (typed.Length == 0 || _syncing) return;
            _tagInput.Text = "";
            Rewrite(q => (q.Trim() + " " + TermFor(typed)).Trim());
        };
        AutomationProperties.SetAutomationId(_tagInput, "log.tag-input");

        _tagBar.Children.Add(_tagInput);
        var field = new Border
        {
            Child = _tagBar,
            Background = Ui.FieldFill,
            BorderBrush = Ui.CardEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(Ui.Gap1),
            MinHeight = 34,
        };

        var reset = Ui.SmallButton(L.T("RangeReset"));
        reset.VerticalAlignment = VerticalAlignment.Center;
        reset.Margin = new Thickness(Ui.Gap2, 0, 0, 0);

        // Everything, not just the tags. The query is the only state there is, so
        // emptying it empties the switches and the period's dates with it.
        reset.Click += (_, _) => Rewrite(_ => "");

        var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, Ui.Gap2) };
        DockPanel.SetDock(reset, Dock.Right);
        row.Children.Add(reset);
        row.Children.Add(field);
        return row;
    }

    /// <summary>The tags of the query as it stands, before the field that takes the next one.</summary>
    private void ShowTags(string query)
    {
        while (_tagBar.Children.Count > 1) _tagBar.Children.RemoveAt(0);

        var at = 0;
        foreach (var term in Terms(query))
        {
            if (IsHidden(term)) continue;
            _tagBar.Children.Insert(at++, TagChip(term));
        }
    }

    private UIElement TagChip(string term)
    {
        var text = new TextBlock { Text = Caption(term), Foreground = Ui.Ink, FontSize = Ui.CaptionSize, VerticalAlignment = VerticalAlignment.Center };
        var cross = Ui.Cross(Ui.Sub, () => Rewrite(q => Without(q, term)), fontSize: 12);
        cross.Margin = new Thickness(Ui.Gap2, 0, 0, 0);

        var inside = new StackPanel { Orientation = Orientation.Horizontal };
        inside.Children.Add(text);
        inside.Children.Add(cross);

        var tag = new Border
        {
            Child = inside,
            Background = Ui.RowFill,
            BorderBrush = Ui.BlockEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(Ui.Gap2, 2, Ui.Gap1 + 2, 2),
            Margin = new Thickness(2),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(tag, Caption(term));
        AutomationProperties.SetAutomationId(tag, "log.tag");
        return tag;
    }

    /// <summary>What a term reads as on its tag: "pilot: Fake Pilot 24", "not: Jita", a word as it is.</summary>
    internal static string Caption(string term)
    {
        var negated = term.StartsWith('-');
        var body = negated ? term[1..] : term;
        var colon = body.IndexOf(':');
        string shown;

        if (colon > 0 && !body.StartsWith('"') && TagFields.TryGetValue(body[..colon], out var key))
            shown = L.T(key) + ": " + Unquote(body[(colon + 1)..]);
        else
            shown = Unquote(body);

        return negated ? L.T("TagNot", shown) : shown;
    }

    private static bool IsHidden(string term)
    {
        var body = term.TrimStart('-');
        var colon = body.IndexOf(':');
        return colon > 0 && NotTags.Contains(body[..colon]);
    }

    private static string Unquote(string value) =>
        value.Length >= 2 && value.StartsWith('"') && value.EndsWith('"') ? value[1..^1] : value;

    /// <summary>
    /// A typed tag as a term: a pilot's name is that pilot, a system's name that
    /// system, anything that already looks like the language goes in as typed,
    /// and the rest is a word - quoted when it has a space, so it stays one.
    /// </summary>
    private string TermFor(string typed)
    {
        if (typed.Contains(':') || typed.StartsWith('-') || typed.StartsWith('"')) return typed;

        var index = _indexProvider();
        var pilot = _knownPilots().Concat(index.Characters).FirstOrDefault(n => n.Equals(typed, StringComparison.OrdinalIgnoreCase));
        if (pilot is not null) return $"char:\"{pilot}\"";

        var system = index.Systems.FirstOrDefault(n => n.Equals(typed, StringComparison.OrdinalIgnoreCase));
        if (system is not null) return $"sys:\"{system}\"";

        return typed.Contains(' ') ? $"\"{typed}\"" : typed;
    }

    /// <summary>Pilots, then systems, for the fragment being typed: those that start with it first.</summary>
    private IEnumerable<string> TagSuggestions(string fragment)
    {
        var index = _indexProvider();
        var pilots = _knownPilots().Concat(index.Characters).Distinct(StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> Matching(IEnumerable<string> names) =>
            names.Where(n => n.StartsWith(fragment, StringComparison.OrdinalIgnoreCase))
                 .Concat(names.Where(n => !n.StartsWith(fragment, StringComparison.OrdinalIgnoreCase)
                                       && n.Contains(fragment, StringComparison.OrdinalIgnoreCase)));

        return Matching(pilots).Concat(Matching(index.Systems));
    }

    /// <summary>
    /// The query cut into terms at the spaces between them: a quoted value, a
    /// bracket and what is inside it stay whole.
    /// </summary>
    internal static List<string> Terms(string query)
    {
        var terms = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var depth = 0;

        foreach (var c in query)
        {
            if (c == '"') quoted = !quoted;
            else if (!quoted && c == '(') depth++;
            else if (!quoted && c == ')') depth = Math.Max(0, depth - 1);

            if (char.IsWhiteSpace(c) && !quoted && depth == 0)
            {
                if (current.Length > 0) { terms.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) terms.Add(current.ToString());
        return terms;
    }

    /// <summary>The query without one term - the first one that reads exactly so.</summary>
    internal static string Without(string query, string term)
    {
        var terms = Terms(query);
        var at = terms.FindIndex(t => t == term);
        if (at >= 0) terms.RemoveAt(at);
        return string.Join(" ", terms);
    }
}
