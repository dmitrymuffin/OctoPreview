using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// Accounts, where groups are made.
///
/// A group can hold whole accounts as well as pilots: the
/// account's place in the rotation is taken by whichever of its pilots is in
/// the game. Two things serve that here, decided by the owner on 15.11 after
/// trying a page of its own:
///
/// - The pilot library switches between "Pilots" and "Accounts". In accounts
///   it lists every account that has pilots as one row - a card of up to three
///   faces and its name - and below a line the pilots on none. An account row
///   is dragged into a group like a pilot; the group takes the account or its
///   pilots, as it holds accounts or pilots. The card is what says "accounts"
///   when the column is folded to faces: a pilot is a round face, an account a
///   card that holds faces.
/// - "Accounts" in the page head opens the list of every account in the
///   inspector, as "Preview settings" opens every preview's settings: who is
///   on which account, renaming, adding, deleting. A pilot dragged from the
///   library onto an account's block is linked to it; the cross unlinks it.
/// </summary>
public sealed partial class PreviewsPanel
{
    private Button? _accountsButton;
    private string? _renamingAccount;

    /// <summary>An account's name: the one given it, or its first pilot's.</summary>
    internal static string TitleOf(AppConfig config, string key)
    {
        if (config.AccountNames.TryGetValue(key, out var name) && !string.IsNullOrWhiteSpace(name)) return name;
        return config.AccountPilots(key).FirstOrDefault() is { } pilot ? L.T("AccountOfPilot", pilot) : L.T("AccountUnknownName");
    }

    /// <summary>Every account, by name.</summary>
    private IReadOnlyList<string> AccountOrder() => _config.Accounts()
        .OrderBy(AccountTitle, StringComparer.CurrentCultureIgnoreCase).ToList();

    private string[] PilotsOf(string account) =>
        _config.AccountPilots(account).OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToArray();

    // ---- the library in accounts ---------------------------------------------------------

    /// <summary>
    /// An account as a little crowd on a card: one face, two corner to corner,
    /// or three - one above two - each ringed so they read apart.
    /// </summary>
    private FrameworkElement AccountCard(IReadOnlyList<string> pilots, bool library = false)
    {
        const double Box = 30;
        var crowd = new Grid { Width = Box, Height = Box };
        void Put(string pilot, double size, double left, double top)
        {
            var face = Face(pilot, size, library, portraitOnly: true);
            face.Children.Add(new Ellipse { Stroke = Ui.PageFill, StrokeThickness = 1.5, IsHitTestVisible = false });
            face.HorizontalAlignment = HorizontalAlignment.Left;
            face.VerticalAlignment = VerticalAlignment.Top;
            face.Margin = new Thickness(left, top, 0, 0);
            crowd.Children.Add(face);
        }
        switch (pilots.Count)
        {
            case 0: break;
            case 1: Put(pilots[0], 28, 1, 1); break;
            case 2: Put(pilots[0], 21, 0, 0); Put(pilots[1], 21, 9, 9); break;
            default: Put(pilots[0], 18, 6, 0); Put(pilots[1], 18, 0, 12); Put(pilots[2], 18, 12, 12); break;
        }
        var card = new Border
        {
            Child = crowd,
            Width = Box + 6,
            Height = Box + 6,
            Padding = new Thickness(2),
            CornerRadius = new CornerRadius(Ui.RadiusBlock),
            Background = Ui.FaceWash,
            BorderBrush = Ui.FaceEdge,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(card, "account.card");
        return card;
    }

    /// <summary>
    /// The library in accounts: every account with pilots as a row - those with
    /// a pilot in the game first, then the rest, each by name - then a line and
    /// the pilots on none.
    /// </summary>
    private void FillLibraryWithAccounts(IReadOnlyList<RosterEntry> entries)
    {
        var running = new HashSet<string>(entries.Where(e => e.IsRunning).Select(e => e.Key), StringComparer.OrdinalIgnoreCase);
        var accounts = AccountOrder()
            .Select(account => (Key: account, Pilots: PilotsOf(account)))
            .Where(a => a.Pilots.Length > 0)
            .Select(a => (a.Key, a.Pilots, Live: a.Pilots.Any(running.Contains)))
            .OrderByDescending(a => a.Live);   // stable: by name within each part
        foreach (var (account, pilots, live) in accounts)
            _libraryStack.Children.Add(LibraryAccountRow(account, pilots, live).Root);

        var loose = entries.Where(e => _config.AccountKey(e.Key) is null).ToArray();
        if (loose.Length == 0) return;
        _libraryStack.Children.Add(new Border { Height = 1, Background = Ui.Hairline, Margin = new Thickness(10, 8, 10, 0) });
        var caption = new TextBlock
        {
            Text = L.T("AccountsUnlinked"), Foreground = Ui.Sub, FontSize = Ui.CaptionSize, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(13, 8, 8, 2), TextTrimming = TextTrimming.CharacterEllipsis,
            Visibility = LibraryFolded ? Visibility.Collapsed : Visibility.Visible,
        };
        _libraryLabels.Add(caption);
        _libraryStack.Children.Add(caption);
        foreach (var entry in loose) _libraryStack.Children.Add(LibraryPilotRow(entry).Root);
    }

    private NavRow LibraryAccountRow(string account, IReadOnlyList<string> pilots, bool live)
    {
        var title = AccountTitle(account);
        var row = new NavRow(LibraryFolded ? FoldedAccountRowHeight : AccountRowHeight, new Thickness(4, 0, 4, 0), title);
        row.Root.Margin = new Thickness(2, 1, 2, 1);
        AutomationProperties.SetAutomationId(row.Root, "pilots.library.account");
        row.Line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // One lamp for the account, in the card's corner as on a face: green while
        // any of its pilots is in the game, grey while none is.
        var lamp = new Ellipse
        {
            Width = 9, Height = 9,
            Fill = live ? Ui.Live : Ui.Sleeping,
            Stroke = Ui.PageFill, StrokeThickness = 2,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -2, -2),
            IsHitTestVisible = false,
        };
        AutomationProperties.SetAutomationId(lamp, "lamp");
        var holder = new Grid { VerticalAlignment = VerticalAlignment.Center, LayoutTransform = _libraryCardScale };
        holder.Children.Add(AccountCard(pilots, library: true));
        holder.Children.Add(lamp);
        row.Line.Children.Add(holder);

        var name = new TextBlock
        {
            Text = title, Foreground = live ? Ui.Ink : Ui.Faint, FontSize = Ui.BodySize, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Ui.Gap2, 0, 0, 0),
            Visibility = LibraryFolded ? Visibility.Collapsed : Visibility.Visible,
        };
        SetColumn(name, 1);
        row.Line.Children.Add(name);
        _libraryLabels.Add(name);

        Draggable(row, account, null, library: true);
        _libraryRows.Add((account, null, row));
        return row;
    }

    private const double AccountRowHeight = 44, FoldedAccountRowHeight = 52;

    /// <summary>Folded, a card grows less than a face does: it is wider to start with and has to fit the column.</summary>
    private readonly ScaleTransform _libraryCardScale = new(1, 1);
    private const double FoldedCardScale = 1.2;

    // ---- the list in the inspector ---------------------------------------------------------

    /// <summary>What the inspector showed before a head toggle opened, to go back to.</summary>
    private (Pick Pick, string Pilot, string Account, HotkeyGroup? Group, Profile? Profile)? _beforeHead;

    /// <summary>The picks the head's toggles open.</summary>
    private static bool IsHeadPick(Pick pick) => pick is Pick.Accounts or Pick.All;

    /// <summary>
    /// The head's "Accounts" is a toggle (owner, 15.11): pressed, the list of
    /// accounts opens; pressed again, the inspector goes back to what it showed.
    /// Whatever has gone in between - the pilot forgotten, the group deleted -
    /// the refresh falls back from as it does for any pick.
    /// </summary>
    private void PickAccounts() => ToggleHead(Pick.Accounts);

    /// <summary>
    /// "Preview settings" is the same kind of toggle (owner, 20.11): pressed
    /// again, it goes back to the group or pilot that was open before it.
    /// </summary>
    private void ToggleAll() => ToggleHead(Pick.All);

    private void ToggleHead(Pick target)
    {
        if (_pick == target)
        {
            if (_beforeHead is { } back)
            {
                (_pick, _pilot, _account, _group, _profile) = back;
                _pilotClient = Client(_groups.Roster(GroupKind.Character), _pilot);
            }
            // Nothing to go back to: the accounts give way to the settings the
            // page opens on, and the settings, opened that way, stay.
            else if (target == Pick.All) return;
            else _pick = Pick.All;
            _beforeHead = null;
            Picked();
            Refresh();
            return;
        }

        // From one toggle to the other the way back stays what it was: the
        // second press returns to the group, not to the other toggle.
        if (!IsHeadPick(_pick)) _beforeHead = (_pick, _pilot, _account, _group, _profile);
        _pick = target;
        Picked();
    }

    private string AccountsSignature()
    {
        var text = new System.Text.StringBuilder("accounts|").Append(_renamingAccount).Append('|');
        foreach (var account in AccountOrder())
        {
            text.Append(account).Append('~').Append(AccountTitle(account)).Append(':');
            foreach (var pilot in PilotsOf(account))
                text.Append(pilot).Append(_groups.Resolve(GroupKind.Character, pilot)?.HasCharacter == true ? "+" : "-").Append(',');
            text.Append('|');
        }
        return text.ToString();
    }

    /// <summary>Every account, a block each: its card and name, its pilots, and what is done to it.</summary>
    private View AccountsView()
    {
        var accounts = AccountOrder();
        var loose = _groups.Roster(GroupKind.Character).Count(e => _config.AccountKey(e.Key) is null);
        var head = Head(Ui.Tile("", Ui.Accent), L.T("GroupByAccounts"),
            new[] { Fact(L.T("AccountsCount", accounts.Count)), Fact(L.T("AccountsLoose", loose)) }, id: "accounts.title");

        var blocks = accounts.Select(AccountBlock).ToList();
        if (accounts.Count == 0) blocks.Add(Explain(L.T("AccountsNone"), 0));

        var add = Ui.Primary(FootButton("", L.T("GroupNewAccount"), "accounts.add"));
        add.Click += (_, _) => AddAccount();
        return new View(head, blocks, Foot("", add));
    }

    private UIElement AccountBlock(string account)
    {
        var pilots = PilotsOf(account);

        var top = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, Ui.Gap2) };
        var card = AccountCard(pilots);
        card.Margin = new Thickness(0, 0, Ui.Gap3, 0);
        DockPanel.SetDock(card, Dock.Left);
        top.Children.Add(card);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var rename = Ui.GhostIcon("", L.T("Rename"), "account.rename");
        rename.Click += (_, _) => StartAccountRename(account);
        var delete = Ui.GhostIcon("", L.T("AccountsDelete"), "account.delete");
        delete.Click += (_, _) => DeleteAccount(account);
        tools.Children.Add(rename);
        tools.Children.Add(delete);
        DockPanel.SetDock(tools, Dock.Right);
        top.Children.Add(tools);

        if (_renamingAccount == account) top.Children.Add(AccountNameField(account));
        else top.Children.Add(new TextBlock
        {
            Text = AccountTitle(account), Foreground = Ui.Ink, FontSize = 15, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        });

        var body = new StackPanel();
        body.Children.Add(top);
        foreach (var pilot in pilots) body.Children.Add(AccountPilotLine(pilot));
        if (pilots.Length == 0)
            body.Children.Add(new TextBlock { Text = L.T("AccountEmptyDrop"), Foreground = Ui.Faint, FontSize = Ui.CaptionSize, Margin = new Thickness(0, Ui.Gap1, 0, 0), TextWrapping = TextWrapping.Wrap });

        var block = new Border
        {
            Child = body,
            Background = Ui.BlockWash,
            BorderBrush = Ui.Hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Ui.RadiusBlock),
            Padding = new Thickness(Ui.Gap4, 12, Ui.Gap3, 12),
            Margin = new Thickness(0, 0, 0, Ui.Gap3),
        };
        AutomationProperties.SetAutomationId(block, "block.account");
        AutomationProperties.SetName(block, AccountTitle(account));
        AccountDrop(block, account);
        return block;
    }

    /// <summary>One pilot of an account: the face, the name, and the cross that unlinks it.</summary>
    private UIElement AccountPilotLine(string pilot)
    {
        var line = new DockPanel { LastChildFill = true, MinHeight = 32 };
        var face = Face(pilot, PilotListPortraitSize);
        face.Margin = new Thickness(7, 0, Ui.Gap2 + 6, 0);
        DockPanel.SetDock(face, Dock.Left);
        line.Children.Add(face);
        var unlink = Ui.GhostIcon("", L.T("AccountUnlink"), "account.unlink");
        unlink.Click += (_, _) => UnlinkPilots(new[] { pilot });
        DockPanel.SetDock(unlink, Dock.Right);
        line.Children.Add(unlink);
        var running = _groups.Resolve(GroupKind.Character, pilot)?.HasCharacter == true;
        line.Children.Add(new TextBlock { Text = pilot, Foreground = running ? Ui.Ink : Ui.Faint, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        AutomationProperties.SetAutomationId(line, "account.pilot");
        AutomationProperties.SetName(line, pilot);
        return line;
    }

    private TextBox AccountNameField(string account)
    {
        var field = Ui.Field(AccountTitle(account), double.NaN);
        field.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(field, "account.name");
        var done = false;
        void Finish(bool keep)
        {
            if (done) return;
            done = true;
            var name = field.Text.Trim();
            if (keep && name.Length > 0 && name != AccountTitle(account)) Did("account", $"renamed {account} '{AccountTitle(account)}' to '{name}'");
            if (keep && name.Length > 0) _config.AccountNames[account] = name;
            _renamingAccount = null;
            AccountsEdited();
        }
        field.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Finish(true); }
            else if (e.Key == Key.Escape) { e.Handled = true; Finish(false); }
        };
        field.LostKeyboardFocus += (_, _) => Finish(true);
        field.Loaded += (_, _) =>
        {
            field.Focus();
            field.SelectAll();
        };
        return field;
    }

    private void StartAccountRename(string account)
    {
        _renamingAccount = account;
        ShowInspector(fromTop: false);
    }

    /// <summary>An account's block: pilots dropped on it are linked to the account.</summary>
    private void AccountDrop(Border block, string account)
    {
        block.AllowDrop = true;
        void Show(bool on) => block.BorderBrush = on ? Ui.Accent : Ui.Hairline;
        block.DragOver += (_, e) =>
        {
            e.Handled = true;
            e.Effects = e.Data.GetData(DragFormat) is DragPayload payload &&
                payload.Keys.Any(key => !AppConfig.IsAccount(key) && _config.AccountKey(key) != account)
                ? DragDropEffects.Move : DragDropEffects.None;
            Show(e.Effects != DragDropEffects.None);
        };
        block.DragLeave += (_, _) => Show(false);
        block.Drop += (_, e) =>
        {
            e.Handled = true;
            Show(false);
            if (e.Data.GetData(DragFormat) is DragPayload payload) AssignPilots(payload.Keys, account);
        };
    }

    // ---- what is done ------------------------------------------------------------------------

    /// <summary>Makes an account named "Account N" and opens the list with its name ready to type.</summary>
    internal void AddAccount()
    {
        var key = AppConfig.NewAccount();
        var taken = _config.Accounts().Select(AccountTitle).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var n = 1;
        while (taken.Contains(L.T("NewAccountName", n))) n++;
        _config.AccountNames[key] = L.T("NewAccountName", n);
        Did("account", $"added {key} '{_config.AccountNames[key]}'");
        _renamingAccount = key;
        _pick = Pick.Accounts;
        AccountsEdited();
        ShowInspector(fromTop: false);
    }

    /// <summary>Links pilots to an account, taking each from whichever it was on. Accounts in the drop are left alone.</summary>
    internal void AssignPilots(IReadOnlyList<string> pilots, string account)
    {
        var moving = pilots.Where(p => !AppConfig.IsAccount(p) && _config.AccountKey(p) != account).ToArray();
        if (moving.Length == 0) return;
        Did("account", $"linked {List(moving.Select(p => _config.AccountKey(p) is { } was ? $"{p} (from {was})" : p))} to {account} '{AccountTitle(account)}'");
        foreach (var pilot in moving) _config.AssignPilotToAccount(pilot, account);
        ClearDragSelection();
        AccountsEdited();
    }

    /// <summary>Takes pilots off their accounts.</summary>
    internal void UnlinkPilots(IReadOnlyList<string> pilots)
    {
        var leaving = pilots.Where(p => _config.AccountKey(p) is not null).ToArray();
        if (leaving.Length == 0) return;
        Did("account", $"unlinked {List(leaving.Select(p => $"{p} (from {_config.AccountKey(p)})"))}");
        foreach (var pilot in leaving) _config.UnlinkPilotFromAccount(pilot);
        AccountsEdited();
    }

    private void DeleteAccount(string account)
    {
        if (Window.GetWindow(this) is { } owner &&
            MessageBox.Show(owner, L.T("AccountsDeleteAsk", AccountTitle(account)), L.T("AccountsDelete"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Did("account", $"deleted {account} '{AccountTitle(account)}': {List(PilotsOf(account))}");
        _config.DeleteAccount(account);
        AccountsEdited();
    }

    /// <summary>Something about the accounts changed: saved, told to the groups that hold accounts, and the panes brought up to date.</summary>
    private void AccountsEdited()
    {
        _save();
        GroupsChanged?.Invoke();
        Changed?.Invoke();
        _librarySignature = "";
        Refresh();
    }
}
