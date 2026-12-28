using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using OctoPreview.Clients;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// Everything the status line says, gathered in one place before a word of it
/// is drawn. The window knows these things; the line only knows how to say them.
/// </summary>
public sealed record StatusFacts
{
    /// <summary>How many clients are running.</summary>
    public int Clients { get; init; }

    /// <summary>Input broadcasters found running alongside - the one thing here that is about the account, not the tool.</summary>
    public IReadOnlyList<string> Broadcasters { get; init; } = Array.Empty<string>();

    /// <summary>Asked-for switches have stopped being answered.</summary>
    public bool SwitchesStuck { get; init; }

    /// <summary>...and the reason is a client running above the tool's integrity.</summary>
    public bool BlockedByElevation { get; init; }

    /// <summary>The player wants the logs tailed at all.</summary>
    public bool LogsWanted { get; init; }

    /// <summary>The gamelog folder is there.</summary>
    public bool LogsFound { get; init; }

    /// <summary>The tail is running.</summary>
    public bool LogsRunning { get; init; }

    public string LogsRoot { get; init; } = "";
    public string GamelogsFolder { get; init; } = "";

    /// <summary>Every pilot in a client and whether their game log and Local log are read; empty while logs are not watched.</summary>
    public IReadOnlyList<Logs.PilotLogs> PilotLogs { get; init; } = Array.Empty<Logs.PilotLogs>();

    public bool ReportBusy { get; init; }

    /// <summary>How many lines the last report holds, or null when none has been built.</summary>
    public int? ReportLines { get; init; }

    /// <summary>What the tool and the clients cost right now, or null before the first reading.</summary>
    public ResourceMeter.Sample? Resources { get; init; }

    /// <summary>Clients whose window went recently, newest last.</summary>
    public IReadOnlyList<LostClients.Entry> Lost { get; init; } = Array.Empty<LostClients.Entry>();

    /// <summary>Pilots who lost the server and are still on screen.</summary>
    public IReadOnlyList<string> Dropped { get; init; } = Array.Empty<string>();

    /// <summary>Hotkeys Windows refused to hand over.</summary>
    public IReadOnlyList<string> FailedHotkeys { get; init; } = Array.Empty<string>();

    /// <summary>The key that ends the pause, while the program's keys are paused; null otherwise.</summary>
    public string? KeysPausedBy { get; init; }

    /// <summary>The graphics card at its limit right now, or null.</summary>
    public Diagnostics.GpuLimit.Episode? GpuLimitNow { get; init; }

    /// <summary>The last time it was, while that is recent enough to be worth saying; null otherwise.</summary>
    public Diagnostics.GpuLimit.Episode? GpuLimitWas { get; init; }

    /// <summary>Memory close to all Windows can hand out, right now, or null.</summary>
    public Diagnostics.MemoryLimit.Episode? MemoryLowNow { get; init; }

    public bool AnyClientMinimised { get; init; }

    /// <summary>The load as numbers on the line itself, or folded into one word. The player's switch in Diagnostics.</summary>
    public bool LoadNumbers { get; init; }

    /// <summary>Why the previews are not on the screen, if the tool put them away.</summary>
    public Preview.PreviewsAway PreviewsAway { get; init; }

    /// <summary>The key that puts the previews away and back, as a player reads it; empty when there is none.</summary>
    public string OverlayKey { get; init; } = "";

    /// <summary>A newer build that is out, as the player knows it ("137"); null when there is none or nobody looked.</summary>
    public string? NewBuild { get; init; }
}

/// <summary>
/// What the tool has to say, at the foot of the menu over the settings: a lamp
/// and a few words a line, and only while something is wrong - or a newer
/// build is out, the one line here that is not a fault. When all is well
/// it says nothing - how many clients and that the logs are read go to the log.
///
/// It was a line under every page, with the mark, the build, the report and the
/// rotation on it. Most of that was furniture: the report is on the logs page,
/// the rotation on the group card, the build at the foot of the settings. What
/// is left is short enough to stand in the menu, and quiet until it is not. In
/// the strip of icons only the lamps stay - the colour says whether to look.
/// </summary>
public sealed class StatusLine : StackPanel
{
    /// <summary>The red of something that went wrong a moment ago - a client gone, a tool running hot.</summary>
    private static readonly Brush Alarm = Ui.Frozen(Color.FromRgb(206, 84, 74));

    private StatusFacts? _facts;
    private bool _compact;

    /// <summary>What was said on the last redraw, for the log - without the load numbers, which change every two seconds.</summary>
    private readonly List<string> _said = new();
    private string _lastSaid = "";

    public StatusLine()
    {
        Margin = new Thickness(8, 0, 4, 10);
    }

    /// <summary>The strip of icons: lamps only, one under another.</summary>
    public bool Compact
    {
        get => _compact;
        set
        {
            if (_compact == value) return;
            _compact = value;
            Margin = value ? new Thickness(0, 0, 0, 10) : new Thickness(8, 0, 4, 10);
            if (_facts is not null) ShowNow(_facts);
        }
    }

    /// <summary>Redraws from the facts.</summary>
    public void Show(StatusFacts facts)
    {
        _facts = facts;
        ShowNow(facts);

        // What the player was told, each time it changes: this is where the tool
        // says "logs not found" or "switching stuck", and a log that does not have
        // it cannot say what the player was looking at.
        var said = string.Join(" | ", _said);
        if (said == _lastSaid) return;
        _lastSaid = said;
        Diagnostics.DevLog.Note("status", said);
    }

    /// <summary>A share of the machine: one decimal below ten, none above - "0.3%", "12%".</summary>
    private static string Cpu(double percent) =>
        percent < 0.05 ? "0" : percent < 10 ? percent.ToString("F1") : percent.ToString("F0");

    private void ShowNow(StatusFacts facts)
    {
        Children.Clear();
        _said.Clear();

        // The resting facts - how many clients, the logs being read - are not
        // shown: the owner found two green lamps under the menu a thing to look
        // at for nothing. They still go to the log, so it says what was true.
        Note(L.T("StatusClients", facts.Clients));

        // Where the previews went, when it was the tool: the first thing to read
        // when they are not there, and not here at all when they are.
        if (facts.PreviewsAway != Preview.PreviewsAway.None)
            Line(Ui.Sleeping, L.T("StatusAway" + facts.PreviewsAway), id: "status.away");

        // The only thing here about the account rather than the tool: a
        // broadcaster running alongside. In the danger colour.
        if (facts.Broadcasters.Count > 0)
            Line(Ui.Danger, L.T("StatusBroadcaster", string.Join(", ", facts.Broadcasters)), Ui.Danger, bold: true);

        // Happening right now, so said before the resting facts below. When the
        // cause is the integrity gap, name it and the remedy.
        if (facts.SwitchesStuck)
            Line(Ui.Danger, L.T(facts.BlockedByElevation ? "StatusElevation" : "StatusSwitchStuck"), Ui.Danger);

        // The logs only when something is wrong with them: red when they are
        // wanted and were never found, a warning when they are wanted and not
        // being read. Read, or switched off by choice, is not news - and with
        // them off a folder that is not there is nothing wrong (owner, 28.12: a
        // newcomer has the logs off and must not be met by an error about them;
        // the settings page says where they are looked for).
        if (facts.LogsWanted && !facts.LogsFound) Line(Ui.Danger, L.T("StatusLogsNone"));
        else if (facts.LogsWanted && !facts.LogsRunning) Line(Ui.Ailing, L.T("StatusWatchOff"), Ui.Ailing);
        else Note(facts.LogsWanted ? L.T("StatusLogsLive") : L.T("StatusLogsOff"));

        // The folder is fine and the tail running, and some clients write nothing
        // into it - said by name, so the player knows which client to look at.
        // No game log means no notifications at all; no Local log only means the
        // system goes unseen after a wormhole, and is said only when the game log
        // is there - with neither, the first line already says it.
        var noGame = facts.PilotLogs.Where(p => p.Game == Logs.LogState.Missing).Select(p => p.Character).ToList();
        var noLocal = facts.PilotLogs.Where(p => p.Game != Logs.LogState.Missing && p.Local == Logs.LogState.Missing).Select(p => p.Character).ToList();
        if (noGame.Count > 0) Line(Ui.Ailing, L.T("StatusLogsSilent", Names(noGame)), Ui.Ailing, id: "status.no-game-log");
        if (noLocal.Count > 0) Line(Ui.Ailing, L.T("StatusLocalSilent", Names(noLocal)), Ui.Ailing, id: "status.no-local-log");

        // What it all costs: only when it is too much, or when the player asked for
        // the numbers (Settings, Diagnostics). Fine is not news.
        var health = facts.Resources is { } reading ? ResourceMeter.Judge(reading) : ResourceMeter.Health.Fine;
        var lamp = health switch
        {
            ResourceMeter.Health.Hot  => Alarm,
            ResourceMeter.Health.Warm => Ui.Ailing,
            _                         => Ui.Live,
        };
        if (facts.Resources is { } sample && facts.LoadNumbers)
        {
            string Costs(double cpu, double? gpu, string? ram)
            {
                var parts = new List<string> { L.T("MeterCpu", Cpu(cpu)) };
                if (gpu is { } g && sample.GpuKnown) parts.Add(L.T("MeterGpu", Cpu(g)));
                if (ram is not null) parts.Add(ram);
                return string.Join("  ", parts);
            }

            Line(lamp, L.T("StatusResourcesOwn") + " " + Costs(sample.OwnCpu, sample.OwnGpu, L.T("MeterRamMb", sample.OwnMemoryMb.ToString("F0"))), log: false);
            Line(null, L.T("StatusResourcesDwm") + " " + Costs(sample.DwmCpu, sample.DwmGpu, null), log: false);
            if (sample.Clients > 0)
                Line(null, L.T("StatusResourcesEve", sample.Clients) + " " + Costs(sample.EveCpu, sample.EveGpu, L.T("MeterRamGb", (sample.EveMemoryMb / 1024).ToString("F1"))), log: false);
        }
        else if (health != ResourceMeter.Health.Fine)
        {
            Line(lamp, L.T("StatusLoad"), Ui.Ailing);
        }

        // Who is not there any more: clients go, constantly, and the only sign of
        // it used to be a preview that stopped being on screen.
        if (facts.Lost.Count > 0)
            Line(Alarm, L.T("StatusLost", string.Join(", ",
                facts.Lost.Reverse().Take(3).Select(l => $"{l.Who} {l.When:HH:mm}"))));

        // And who lost the server but is still on screen - the window looks normal,
        // which is exactly why it needs saying.
        if (facts.Dropped.Count > 0)
            Line(Ui.Ailing, L.T("StatusDropped", string.Join(", ", facts.Dropped)));

        if (facts.LogsWanted && !facts.LogsFound) Line(null, L.T("StatusLogsBad", facts.GamelogsFolder), Ui.Ailing);
        if (health == ResourceMeter.Health.Hot) Line(null, L.T("StatusResourcesHigh", ResourceMeter.LogPath), Ui.Ailing);
        // The card at its limit: the clients share it and the one in front loses
        // frames. While it lasts, and for a while after, so a drop the player
        // noticed in a fight can be matched to it.
        if (facts.GpuLimitNow is { } limit)
            Line(Ui.Ailing, L.T("StatusGpuLimit", limit.Length.TotalSeconds.ToString("F0")), Ui.Ailing);
        else if (facts.GpuLimitWas is { } was)
            Line(Ui.Ailing, L.T("StatusGpuLimitWas", was.From.ToLocalTime().ToString("HH:mm"), was.Length.TotalSeconds.ToString("F0")), Ui.Ailing);

        // Memory close to the ceiling: a client refused more closes. A light
        // warning by the owner's word - a yellow lamp and plain words, only
        // while it lasts; the numbers are in resources.log.
        if (facts.MemoryLowNow is { } memory)
            Line(Ui.Ailing, L.T("StatusMemoryLow", (memory.PeakMb / 1024).ToString("F0"), (memory.CeilingMb / 1024).ToString("F0")), id: "status.memory-low");

        // While it lasts: a pause forgotten is "the keys stopped working".
        if (facts.KeysPausedBy is { } pauseKey) Line(Ui.Ailing, L.T("StatusKeysPaused", Input.Gesture.Display(pauseKey)), Ui.Ailing);
        if (facts.FailedHotkeys.Count > 0) Line(Ui.Ailing, L.T("StatusHotkeys", string.Join(", ", facts.FailedHotkeys.Select(Input.Gesture.Display))), Ui.Ailing);

        // Only while it is true: a minimised client is exactly when a preview goes
        // blank, and that is when this sentence explains something.
        if (facts.AnyClientMinimised) Line(Ui.Ailing, L.T("StatusMinimised"), Ui.Ailing);

        // Not a fault, so last and in the accent: there is a newer build, and the
        // button for it is in Settings. Nothing happens until it is pressed.
        if (facts.NewBuild is { } build) Line(Ui.Accent, L.T("StatusUpdate", build), id: "status.update");
    }

    /// <summary>Up to three names, then how many more: a status line, not a roster.</summary>
    internal static string Names(IReadOnlyList<string> names) =>
        names.Count <= 3
            ? string.Join(", ", names)
            : string.Join(", ", names.Take(3)) + " " + L.T("StatusAndMore", names.Count - 3);

    /// <summary>Said to the log only, not shown.</summary>
    private void Note(string text) => _said.Add(text);

    /// <summary>One line: a lamp (or room for one) and the words; in the strip, the lamp alone.</summary>
    private void Line(Brush? lamp, string text, Brush? ink = null, bool bold = false, string? id = null, bool log = true)
    {
        if (log) _said.Add(text);
        if (_compact && lamp is null) return;

        var dot = new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = lamp ?? Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 5, 8, 0),
        };
        if (_compact)
        {
            dot.HorizontalAlignment = HorizontalAlignment.Center;
            dot.Margin = new Thickness(0, 3, 0, 3);
            AutomationProperties.SetName(dot, text);
            Children.Add(dot);
            return;
        }

        var words = new TextBlock
        {
            Text = text,
            Foreground = ink ?? Ui.Sub,
            FontSize = Ui.CaptionSize,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
        };
        if (id is not null) AutomationProperties.SetAutomationId(words, id);

        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        DockPanel.SetDock(dot, Dock.Left);
        line.Children.Add(dot);
        line.Children.Add(words);
        Children.Add(line);
    }
}
