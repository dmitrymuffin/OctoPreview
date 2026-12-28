using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using OctoPreview.ClientSettings;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// What the page says and what it does: the plan and its summary, and the
/// transfer, the undo, the export and the import - every one of which goes
/// through SettingsTransfer or SettingsPack and never writes a game file itself.
/// </summary>
public sealed partial class ClientSettingsPanel
{
    // ---- what the page says ----------------------------------------------------

    /// <summary>
    /// An account in a sentence or a list: the pilots known to be on it - a
    /// number alone means nothing to anyone - and the number after, because it
    /// is what the file is called.
    /// </summary>
    private string AccountName(SettingsFile account, long? without = null)
    {
        var everyone = _real.Concat(_packs).SelectMany(p => p.Characters).Select(c => c.Id).Distinct();
        var pilots = AccountEvidence.PilotsOf(Memory, account.Id, everyone)
            .Where(id => id != without)
            .Select(NameOf)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var number = L.T("ClientSettingsAccountId", account.Id);
        if (pilots.Count == 0) return $"{number}  ·  {L.T("ClientSettingsAccountSaved", account.Modified.ToString("dd.MM HH:mm"))}";

        var shown = string.Join(", ", pilots.Take(3)) + (pilots.Count > 3 ? $" +{pilots.Count - 3}" : "");
        return $"{shown}  ·  {number}";
    }

    /// <summary>What a file carries, in the player's words - or that it cannot be read, which also means it will not be copied.</summary>
    private TextBlock Holds(SettingsFile file, double top, string? caption = null)
    {
        try
        {
            byte[] bytes;
            using (var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                bytes = memory.ToArray();
            }

            var sections = BlueMarshal.Sections(bytes).ToDictionary(s => s.Name, s => s, StringComparer.Ordinal);
            MarshalSection? Section(string name) => sections.TryGetValue(name, out var s) ? s : null;
            var kb = Math.Max(1, bytes.Length / 1024);

            var text = file.IsCharacter
                ? L.T("ClientSettingsHoldsCharacter",
                      Section("windows")?.Count("windowSizesAndPositions_1") ?? 0, kb)
                : L.T("ClientSettingsHoldsAccount",
                      Section("overview")?.Count("overviewProfilePresets") ?? 0,
                      Section("overview")?.Count("tabsettings_new") ?? 0,
                      Section("cmd")?.Count("customCmds") ?? 0,
                      Section("suppress")?.Items ?? 0, kb);

            if (caption is not null) text = L.T(caption) + " " + text;
            text += "\n" + L.T("ClientSettingsAccountSaved", file.Modified.ToString("dd.MM.yyyy HH:mm"));
            return Ui.Hint(text, top);
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            Diagnostics.Problems.SettingsFolder.ReportOnce(file.Path, ex);
            var bad = Ui.Hint(Diagnostics.Problems.SettingsFolder.Tell(L.T("ClientSettingsUnreadable", ex.Message)), top);
            bad.Foreground = Ui.Ailing;
            return bad;
        }
    }

    /// <summary>
    /// The accounts that receive the overview, shortcuts and sound: those of the
    /// ticked pilots, when the player asked for that half at all. Not the
    /// reference's own account in the same profile - its pilots already share it.
    /// </summary>
    private HashSet<long> ReceivingAccounts()
    {
        if (!Memory.WithAccount || _target is null) return new HashSet<long>();

        var own = SameProfile ? ReferenceAccount()?.Id : null;
        return _pilots
            .Select(p => AccountIn(_target, p))
            .Where(a => a is not null && a != own)
            .Select(a => a!.Value)
            .ToHashSet();
    }

    /// <summary>Everything the choice on the page asks for, whether or not the file is already there.</summary>
    private IReadOnlyList<CopyStep> Asked()
    {
        if (_source is null || _target is null) return Array.Empty<CopyStep>();

        // Each half only when its switch is on: the windows, the account's.
        var accounts = ReceivingAccounts();
        return SettingsTransfer.Plan(
            Memory.WithWindows ? ReferenceCharacter() : null, _target.Characters.Where(c => _pilots.Contains(c.Id)),
            ReferenceAccount(), _target.Accounts.Where(a => accounts.Contains(a.Id)), Memory.KeepChat);
    }

    /// <summary>How many files a press of "Copy" would write - for a test to hold the plan to.</summary>
    internal int Planned => Plan().Count;

    /// <summary>What will actually be written: what was asked for, less the files that already are the reference's, byte for byte.</summary>
    private IReadOnlyList<CopyStep> Plan() => Asked().Where(s => !AlreadyLike(s)).ToList();

    /// <summary>What was asked for and is already there: written over, it would change nothing.</summary>
    private List<CopyStep> AlreadyThere() => Asked().Where(AlreadyLike).ToList();

    /// <summary>
    /// The answers to "is this file already the reference's", by both files'
    /// path, size and time: a file the game has written since is a new question,
    /// and one it has not is not read again on every tick of a box.
    /// </summary>
    private readonly Dictionary<(string, long, DateTime, string, long, DateTime, bool), bool> _alike = new();

    private bool AlreadyLike(CopyStep step)
    {
        var (source, target) = (step.Source, step.Target);
        if (source.Path.Equals(target.Path, StringComparison.OrdinalIgnoreCase)) return true;

        // Keeping the chat, the file written is not the source's size: only reading tells.
        var keep = step.KeepChat && target.IsCharacter;
        if (!keep && source.Size > 0 && target.Size > 0 && source.Size != target.Size) return false;

        var key = (source.Path, source.Size, source.Modified, target.Path, target.Size, target.Modified, keep);
        if (!_alike.TryGetValue(key, out var same))
            _alike[key] = same = SettingsTransfer.Holds(step);
        return same;
    }

    /// <summary>Whether a pilot's window layout is already the reference's: their row says so.</summary>
    private bool LikeReference(long pilot) =>
        ReferenceCharacter() is { } reference
        && _target?.Characters.FirstOrDefault(c => c.Id == pilot) is { } file
        && AlreadyLike(new CopyStep(reference, file, Memory.KeepChat));

    /// <summary>How a line of the summary is said: plainly, as a catch, or as small print.</summary>
    private enum SumKind { Plain, Catch, Small }

    /// <summary>
    /// What will happen, by name: who gets the windows, which accounts get the
    /// overview, and the catches a number would hide - who else is on those
    /// accounts and gets it with them, and who gets the windows only.
    /// </summary>
    private List<(string Text, SumKind Kind)> Summary(IReadOnlyList<CopyStep> steps)
    {
        var lines = new List<(string, SumKind)>();

        if (_reference is not { } reference)
        {
            lines.Add((L.T("ClientSettingsSumPickFrom"), SumKind.Small));
            return lines;
        }

        if (!Memory.WithWindows && !Memory.WithAccount)
        {
            lines.Add((L.T("ClientSettingsSumPickWhat"), SumKind.Small));
            return lines;
        }

        var there = AlreadyThere();
        var thereNames = there.Select(s => s.Target.IsCharacter ? NameOf(s.Target.Id) : AccountName(s.Target)).ToList();
        var skipped = there.Count == 0 ? null : L.T("ClientSettingsSumAlready", Few(thereNames));

        if (_target is null || steps.Count == 0)
        {
            lines.Add(skipped is null
                ? (L.T("ClientSettingsSumPickTo", NameOf(reference)), SumKind.Small)
                : (L.T("ClientSettingsSumNothingNew"), SumKind.Plain));
            if (skipped is not null) lines.Add((skipped, SumKind.Small));
            return lines;
        }

        var windows = steps.Where(s => s.Target.IsCharacter).Select(s => NameOf(s.Target.Id)).ToList();
        if (windows.Count > 0)
        {
            lines.Add((L.T("ClientSettingsSumWindows", NameOf(reference), Few(windows)), SumKind.Plain));
            if (Memory.KeepChat) lines.Add((L.T("ClientSettingsSumKeepChat"), SumKind.Small));
        }

        var accounts = steps.Where(s => !s.Target.IsCharacter).Select(s => s.Target).ToList();
        if (accounts.Count > 0)
        {
            var named = accounts.Select(a => AccountName(a)).ToList();
            lines.Add((L.T("ClientSettingsSumAccounts", named.Count <= 2 ? string.Join("; ", named) : L.T("ClientSettingsAccounts", named.Count)), SumKind.Plain));

            var ticked = steps.Where(s => s.Target.IsCharacter).Select(s => s.Target.Id).ToHashSet();
            var also = accounts
                .SelectMany(a => AccountEvidence.PilotsOf(Memory, a.Id, _target.Characters.Select(c => c.Id)))
                .Where(id => !ticked.Contains(id) && id != reference)
                .Select(NameOf)
                .Distinct()
                .ToList();
            if (also.Count > 0) lines.Add((L.T("ClientSettingsSumAlso", Few(also)), SumKind.Catch));
        }

        if (Memory.WithAccount)
        {
            if (ReferenceAccount() is null)
            {
                lines.Add((L.T("ClientSettingsSumNoRefAccount"), SumKind.Catch));
            }
            else
            {
                var loose = _pilots.Where(p => AccountIn(_target, p) is null).Select(NameOf)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                if (loose.Count > 0)
                    lines.Add((L.T(Memory.WithWindows ? "ClientSettingsSumWindowsOnly" : "ClientSettingsSumAccountUnknown", Few(loose)), SumKind.Catch));
            }
        }

        foreach (var line in SetLines(Asked())) lines.Add((line, SumKind.Catch));

        if (skipped is not null) lines.Add((skipped, SumKind.Small));
        lines.Add((L.T("ClientSettingsSumBackup"), SumKind.Small));
        return lines;
    }

    /// <summary>
    /// A few names, and how many more: the summary said every pilot by name,
    /// twenty to a line, and nobody read past the third.
    /// </summary>
    private static string Few(IReadOnlyList<string> names) =>
        names.Count <= 3 ? string.Join(", ", names) : L.T("ClientSettingsFew", string.Join(", ", names.Take(2)), names.Count - 2);

    private static string Said(IEnumerable<(string Text, SumKind Kind)> lines) =>
        string.Join("\n", lines.Select(l => l.Text));

    private void UpdateSummary()
    {
        var steps = Plan();
        SyncChips();

        if (_summary is not null)
        {
            _summary.Children.Clear();
            foreach (var (text, kind) in Summary(steps))
            {
                _summary.Children.Add(new TextBlock
                {
                    Text = text,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = kind switch
                    {
                        SumKind.Catch => Ui.Ailing,
                        SumKind.Small => Ui.Sub,
                        _             => Ui.Ink,
                    },
                    FontSize = kind == SumKind.Small ? 11 : Ui.BodySize,
                    Margin = new Thickness(0, kind == SumKind.Small ? 6 : 8, 0, 0),
                });
            }
        }

        // "Copy", without a count: "28 files" was a count of the game's files
        // that nobody thinks in - 21 pilots and 7 accounts, which the summary
        // beside it says in pilots and accounts.
        if (_apply is not null) _apply.IsEnabled = steps.Count > 0 && _running == 0;

        if (_remember is not null) _remember.IsEnabled = !IsPack(_source) && _reference is not null && _pilots.Count > 0;
    }

    // ---- the things that change something -------------------------------------------

    /// <summary>Makes a pilot the one the others are made like.</summary>
    internal void MakeReference(long pilot)
    {
        if (_source?.Characters.Any(c => c.Id == pilot) != true) return;

        _reference = pilot;

        // Everyone else, until the player says otherwise: "make my pilots like
        // this one" is the usual wish, and it used to start with a dozen ticks.
        // The summary says who gets what, and every copy can be taken back.
        if (OpenedSet is { } set) TickTheSet(set);
        else if (!_toldWho && _target is not null)
        {
            _pilots.Clear();
            foreach (var other in _target.Characters) _pilots.Add(other.Id);
        }
        if (SameProfile) _pilots.Remove(pilot);

        Rebuild();
    }

    /// <summary>
    /// Says which account a pilot is on, or that it is not known - the player's
    /// word, which outranks what the tool worked out. "Not known" over a guess is
    /// also their word: the guess is dropped rather than left to come back.
    /// </summary>
    internal void SetAccount(long pilot, long? account)
    {
        var key = pilot.ToString();
        if (account is { } id) Memory.AccountOf[key] = id.ToString();
        else
        {
            Memory.AccountOf.Remove(key);
            Memory.Sightings.Remove(key);
        }

        _save();
        Rebuild();
    }

    private void Apply()
    {
        var steps = Plan();
        if (steps.Count == 0) return;

        var reference = _reference is { } r ? NameOf(r) : "";
        var answer = MessageBox.Show(
            L.T("ClientSettingsConfirm", reference, Said(Summary(steps))),
            L.T("ClientSettingsConfirmTitle"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        Carry();
    }

    /// <summary>The transfer itself, once it has been agreed to. Internal so a test can run it without the question.</summary>
    internal void Carry()
    {
        var steps = Plan();
        if (steps.Count == 0) return;
        Run(steps, L.T("ClientSettingsNoteTransfer", _reference is { } r ? NameOf(r) : ""), Asked());
    }

    /// <param name="note">What the dated copy is made before, for the list of points to go back to.</param>
    /// <param name="asked">Everything chosen, the files that were alike already among it: what the sets go by.</param>
    private void Run(IReadOnlyList<CopyStep> steps, string note, IReadOnlyList<CopyStep> asked)
    {
        var contradicted = Contradicted(asked);

        TransferResult result;
        try { result = SettingsTransfer.Apply(steps, _root, _backupFolder, ClientsRunning, note: note); }
        catch (Exception ex)
        {
            result = new TransferResult(TransferError.CopyFailed, null, 0, ex.Message);
            result.Problem?.Report("carrying settings over, it threw", ex);
        }

        // Nothing written, nothing changed. Written in part is a failure the
        // player will repeat, and the pilots it reached are already theirs.
        var sets = result.Done > 0 ? SetsAfter(asked, contradicted) : "";

        var (text, bad) = result.Ok ? Checked(steps, result) : (Explain(result), true);
        Say(text + sets, bad);

        Reload();
    }

    /// <summary>
    /// What a transfer that reported success is seen to have done: every file
    /// read again from the disk and held against its source. "Done" said only
    /// once it is seen; a file that does not match is named - a client started
    /// in that second, or something else holding the folder, would show here.
    /// </summary>
    private (string Text, bool Bad) Checked(IReadOnlyList<CopyStep> steps, TransferResult result)
    {
        var copy = Path.GetFileName(result.Backup ?? "");
        var unlike = SettingsTransfer.Unlike(steps);

        if (unlike.Count == 0) return (L.T("ClientSettingsDoneChecked", steps.Count, copy), false);

        var names = unlike.Select(s => s.Target.IsCharacter ? NameOf(s.Target.Id) : AccountName(s.Target)).Distinct();
        return (L.T("ClientSettingsDoneUnlike", steps.Count - unlike.Count, steps.Count, string.Join(", ", names), copy), true);
    }

    /// <summary>The automatic sets that would lay their own layout over pilots this copy brings back.</summary>
    private List<LayoutSyncRule> Overwriting(BackupInfo point) =>
        Memory.Sets.Where(set => set.Enabled && point.Entries.Any(e =>
            e.IsCharacter && e.Installation + "/" + e.Profile == LayoutSets.TargetOf(set)
            && set.Receivers.Contains(e.Id.ToString()) && !set.Own.Contains(e.Id.ToString()))).ToList();

    private void Undo(BackupInfo point)
    {
        var when = point.When.ToString("dd.MM.yyyy HH:mm:ss");

        var answer = MessageBox.Show(
            L.T("ClientSettingsUndoConfirm", when, PointHolds(point))
                + (Overwriting(point) is { Count: > 0 } sets ? "\n\n" + L.T("ClientSettingsUndoAuto", NamesOf(sets)) : ""),
            L.T("ClientSettingsConfirmTitle"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        GoBack(point);
    }

    /// <summary>The going back itself, once it has been agreed to. Internal so a test can run it without the question.</summary>
    internal void GoBack(BackupInfo point)
    {
        var when = point.When.ToString("dd.MM.yyyy HH:mm:ss");

        TransferResult result;
        try
        {
            result = SettingsTransfer.Restore(point.Path, _root, _backupFolder, ClientsRunning,
                note: L.T("ClientSettingsNoteRestore", when));
        }
        catch (Exception ex)
        {
            result = new TransferResult(TransferError.CopyFailed, null, 0, ex.Message);
            result.Problem?.Report("putting settings back, it threw", ex);
        }

        // Left on, a set would lay the same pilots out again at the next close,
        // and the copy would have been put back for nothing. The set itself
        // stays: switching it on again is one press.
        var off = "";
        if (result.Done > 0 && Overwriting(point) is { Count: > 0 } overwriting)
        {
            foreach (var set in overwriting) set.Enabled = false;
            _save();
            Diagnostics.DevLog.Note("transfer", $"switched off, pilots put back from a copy: {NamesOf(overwriting)}");
            off = " " + L.T("ClientSettingsAutoNowOff", NamesOf(overwriting));
        }

        if (result.Ok) Say(L.T("ClientSettingsUndone", result.Done, when) + off, bad: false);
        else Say(Explain(result) + off, bad: true);

        Reload();
    }

    /// <summary>The reference as one file to hand to somebody else.</summary>
    private void Export(SettingsFile character, SettingsFile? account)
    {
        var name = string.Concat(NameOf(character.Id).Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = name + SettingsPack.Extension,
            Filter = L.T("ClientSettingsFilter") + " (*.zip)|*.zip",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var files = account is null ? new[] { character } : new[] { character, account };
            SettingsPack.Export(dialog.FileName, files, _names);
            Say(L.T("ClientSettingsExported", dialog.FileName), bad: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            Say(Diagnostics.Problems.PackExport.ReportAndTell(L.T("ClientSettingsExportFailed", ex.Message), dialog.FileName, ex), bad: true);
        }

        Rebuild();
    }

    /// <summary>Somebody else's file, taken in and offered as a source.</summary>
    private void Import()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = L.T("ClientSettingsFilter") + " (*.zip)|*.zip" };
        if (dialog.ShowDialog() != true) return;
        TakeIn(dialog.FileName);
    }

    /// <summary>Internal so a test can take a pack in without a file dialog.</summary>
    internal void TakeIn(string zipPath)
    {
        var result = SettingsPack.Import(zipPath, _packsFolder);
        if (!result.Ok)
        {
            Say(Diagnostics.Problems.PackImport.ReportAndTell(L.T("ClientSettingsImportFailed", result.Problem), $"{Path.GetFileName(zipPath)}: {result.Problem}"), bad: true);
            Rebuild();
            return;
        }

        if (Learn(result.Names)) _save();

        var packs = SettingsPack.Taken(_packsFolder);
        var taken = packs.FirstOrDefault(p => p.Path.Equals(result.Folder, StringComparison.OrdinalIgnoreCase));

        Say(L.T("ClientSettingsImported", taken?.Installation ?? Path.GetFileName(zipPath)), bad: false);

        _packs = packs;
        if (taken is not null)
        {
            // A file with one pilot in it has one possible reference: it is chosen.
            _setId = null;
            _source = taken;
            _reference = taken.Characters.Count == 1 ? taken.Characters[0].Id : null;
        }

        KeepChoicesThatStillExist();
        Rebuild();
    }

    /// <summary>The failure in the player's words, with its code (the transfer has already written it down).</summary>
    private static string Explain(TransferResult result)
    {
        var words = result.Error switch
        {
            TransferError.ClientsRunning   => L.T("ClientSettingsErrClients"),
            TransferError.SourceUnreadable => L.T("ClientSettingsErrSource", result.Detail),
            TransferError.OutsideRoot      => L.T("ClientSettingsErrOutside", result.Detail),
            TransferError.BackupFailed     => L.T("ClientSettingsErrBackup", result.Detail),
            TransferError.CopyFailed       => L.T("ClientSettingsErrCopy", result.Done, result.Detail),
            TransferError.NoBackup         => L.T("ClientSettingsErrNoBackup", result.Detail),
            TransferError.ChatNotKept      => L.T("ClientSettingsErrChat", result.Detail),
            _                              => L.T("ClientSettingsSumPickFrom"),
        };
        return result.Problem?.Tell(words) ?? words;
    }

    private void Say(string text, bool bad)
    {
        _said = text;
        _saidBad = bad;
    }

    /// <summary>Opens the folder of dated copies, making it first: before the first transfer there is none.</summary>
    private static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            Diagnostics.Problems.BackupsFolder.Report(folder, ex);
            return;
        }

        Interop.Explorer.ShowFolder(folder);
    }
}
