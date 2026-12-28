using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using OctoPreview.Localization;
using OctoPreview.Logs.Index;
using OctoPreview.Logs.Query;

namespace OctoPreview.Controls;

/// <summary>
/// The search: the expression run over the report's index on a worker, the
/// count and the sum it comes to, and the colour a kind of line wears.
/// </summary>
public sealed partial class LogToolPanel
{
    private static readonly Brush ColDamageIn  = Ui.Frozen(Color.FromRgb(226, 75, 74));
    private static readonly Brush ColDamageOut = Ui.Frozen(Color.FromRgb(239, 159, 39));
    private static readonly Brush ColTackle    = Ui.Frozen(Color.FromRgb(127, 119, 221));
    private static readonly Brush ColDecloak   = Ui.Frozen(Color.FromRgb(55, 138, 221));
    private static readonly Brush ColMining    = Ui.Frozen(Color.FromRgb(151, 196, 89));
    private static readonly Brush ColChat      = Ui.Frozen(Color.FromRgb(120, 126, 138));
    private static readonly Brush ColMove      = Ui.Frozen(Color.FromRgb(90, 96, 108));
    private static readonly Brush ColLogi      = Ui.Frozen(Color.FromRgb(93, 202, 165));
    private static readonly Brush ColLogiOut   = Ui.Frozen(Color.FromRgb(96, 173, 209));
    private static readonly Brush ColOther     = Ui.Frozen(Color.FromRgb(70, 74, 84));

    // ---- searching ---------------------------------------------------------

    private void Search()
    {
        var index = _indexProvider();
        var text = _box.Query;

        // Before anything else: a search still running over the report before
        // this one must not put its rows back over an empty one.
        _running?.Cancel();

        if (index.Visible == 0)
        {
            _hint.Text = L.T(_busy ? "LogBuilding" : "ReportNone");
            _hint.Visibility = Visibility.Visible;
            _results.ItemsSource = null;
            _stats.Text = "";
            return;
        }

        var cts = new CancellationTokenSource();
        _running = cts;
        var token = cts.Token;

        Task.Run(() =>
        {
            var query = QueryLanguage.Compile(text, index);

            var matches = new List<int>(1024);
            long sum = 0;

            // Backwards: newest first is what anyone opening a log wants to see,
            // and the array is already in time order.
            for (int i = index.Count - 1; i >= 0; i--)
            {
                if (token.IsCancellationRequested) return;
                if (!query.Match(index, i)) continue;

                matches.Add(i);
                sum += index.Records[i].Amount;
            }

            var terms = HighlightTerms(text);
            var stats = Describe(index, matches, sum);

            Dispatcher.BeginInvoke(() =>
            {
                if (token.IsCancellationRequested) return;

                _results.ItemsSource = new RowSource(index, matches, terms);
                _stats.Text = stats;
                _hint.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (matches.Count == 0) _hint.Text = L.T("LogNothing");
                if (matches.Count > 0) _results.ScrollIntoView(_results.Items[0]);
            });
        }, token);
    }

    private static string Describe(LogIndex index, List<int> matches, long sum)
    {
        if (matches.Count == 0) return L.T("LogNothing");

        var oldest = new DateTime(index.Records[matches[^1]].Ticks);
        var newest = new DateTime(index.Records[matches[0]].Ticks);

        var line = L.T("LogFound", matches.Count.ToString("N0"), index.Visible.ToString("N0"));
        if (sum > 0) line += "   |   " + L.T("LogSum", sum.ToString("N0"));
        line += "   |   " + oldest.ToString("yyyy-MM-dd HH:mm") + "  ..  " + newest.ToString("yyyy-MM-dd HH:mm");
        return line;
    }

    /// <summary>
    /// What to paint inside the matched lines. Field values count too: after
    /// who:Sleepless it is the word Sleepless the eye is hunting for in the text.
    /// </summary>
    private static string[] HighlightTerms(string query)
    {
        var terms = new List<string>();
        foreach (var token in QueryLanguage.Tokenize(query))
        {
            if (token.Role is not (TokenRole.Text or TokenRole.Value)) continue;

            var slice = query.Substring(token.Start, token.Length).Trim('"');
            if (slice.Length >= 2 && slice[0] is not ('>' or '<' or '=')) terms.Add(slice);
        }
        return terms.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static Brush AccentFor(RecordKind kind) => kind switch
    {
        RecordKind.DamageIn or RecordKind.MissIn => ColDamageIn,
        RecordKind.DamageOut or RecordKind.MissOut => ColDamageOut,
        RecordKind.TackleOnUs or RecordKind.TackleByUs or RecordKind.TackleOther => ColTackle,
        RecordKind.Decloak or RecordKind.Jammed or RecordKind.TargetLocksBroken or RecordKind.JamByUs => ColDecloak,
        RecordKind.Mining or RecordKind.Bounty or RecordKind.Salvage
            or RecordKind.Compression or RecordKind.Trade => ColMining,
        RecordKind.CommandBurst => ColLogiOut,
        RecordKind.TargetLost or RecordKind.Reload => ColDamageOut,
        RecordKind.WormholeCollapse => ColTackle,
        RecordKind.RemoteRepairReceived or RecordKind.RemoteRepairGiven
            or RecordKind.CapTransferReceived or RecordKind.CapTransferGiven
            or RecordKind.CapDrainedByUs or RecordKind.CapDrainedFromUs => ColLogi,
        RecordKind.Chat or RecordKind.ChatSystem => ColChat,
        RecordKind.Jump or RecordKind.Undock or RecordKind.SystemChange or RecordKind.Disconnect
            or RecordKind.CloneJump or RecordKind.Autopilot or RecordKind.FleetWarp => ColMove,
        _ => ColOther,
    };
}
