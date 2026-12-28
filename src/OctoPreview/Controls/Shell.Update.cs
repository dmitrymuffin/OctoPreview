using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;
using OctoPreview.Updates;

namespace OctoPreview.Controls;

/// <summary>
/// The update button of the side menu: at its foot, over the settings, and
/// there only while a newer version is on offer - a menu holds no item that
/// does nothing. Our crab is its icon, the one that walks along the update
/// screen; it stands still here and shuts its claws under the pointer.
///
/// A press does not update anything by itself: it opens the update screen
/// (<see cref="UpdateAsked"/>), where the player picks - so a stray click in
/// the middle of a fight costs a window to close, not a restart. While the
/// version is on its way in, the item says how far it is and takes no press.
///
/// Nothing in it moves or blinks when a version is found: it is there the
/// next time the player looks at the menu.
/// </summary>
public sealed partial class Shell
{
    /// <summary>What the update button says; null when there is nothing to offer.</summary>
    /// <param name="Title">"Update", or what is going on: "Downloading", "Installing".</param>
    /// <param name="Note">Beside it, in the accent: the version, or how far the download is.</param>
    /// <param name="Name">What it is called for a screen reader: "Update to version 1.0.1-beta".</param>
    /// <param name="Busy">On its way in: shown, not pressed.</param>
    public sealed record UpdateOffer(string Title, string Note, string Name, bool Busy = false)
    {
        /// <summary>
        /// What the menu shows for where the check stands. A version the player
        /// skipped is not offered here - Settings still have it.
        /// </summary>
        public static UpdateOffer? From(UpdateState state, bool skipped)
        {
            if (state.Found is not { } found) return null;
            var version = found.Version.Shown;
            return state.Stage switch
            {
                UpdateStage.Available or UpdateStage.DownloadFailed or UpdateStage.ApplyFailed when !skipped
                    => new UpdateOffer(L.T("UpdateMenu"), version, L.T("UpdateMenuName", version)),
                UpdateStage.Downloading
                    => new UpdateOffer(L.T("UpdateMenuDownloading"), state.Percent + "%", L.T("UpdateDownloading", version, state.Percent), Busy: true),
                UpdateStage.Restarting
                    => new UpdateOffer(L.T("UpdateMenuInstalling"), version, L.T(state.Restarts ? "UpdateRestarting" : "UpdateClosing", version), Busy: true),
                _ => null,
            };
        }
    }

    /// <summary>The update button was pressed: the window opens the update screen.</summary>
    public event Action? UpdateAsked;

    private UpdateOffer? _offer;

    /// <summary>Puts the update button in the menu, changes what it says, or takes it out (null).</summary>
    public void ShowUpdate(UpdateOffer? offer)
    {
        if (Equals(offer, _offer)) return;
        if ((offer is null) != (_offer is null) || offer?.Busy != _offer?.Busy)
            DevLog.Note("ui", offer is null ? "menu: update button gone" : $"menu: update button \"{offer.Title} {offer.Note}\"");
        _offer = offer;
        _main?.Update?.Show(offer);
        _peekView?.Update?.Show(offer);
    }

    /// <summary>The update button as it stands in the menu on screen - for a test.</summary>
    internal UpdateOffer? UpdateShown => _main?.Update is { Host.Visibility: Visibility.Visible } ? _offer : null;

    /// <summary>One menu's update button and the parts that change.</summary>
    private sealed class UpdateItem
    {
        public required Button Host { get; init; }
        public TextBlock? Title { get; init; }
        public TextBlock? Note { get; init; }

        public void Show(UpdateOffer? offer)
        {
            Host.Visibility = offer is null ? Visibility.Collapsed : Visibility.Visible;
            if (offer is null) return;

            if (Title is not null) Title.Text = offer.Title;
            if (Note is not null) Note.Text = offer.Note;
            Host.IsHitTestVisible = !offer.Busy;
            Host.Focusable = !offer.Busy;
            Host.Cursor = offer.Busy ? null : System.Windows.Input.Cursors.Hand;
            AutomationProperties.SetName(Host, offer.Name);
        }
    }

    private UpdateItem MakeUpdateItem(bool wide, bool peek)
    {
        var open = CrabSprite.Picture(claws: 0);
        var shut = CrabSprite.Picture(claws: 1);

        // Two pixels to a dot: at one the crab is a smudge, and between the two the dots come out uneven.
        var crab = new Image
        {
            Source = open,
            Width = CrabSprite.Width * 2,
            Height = CrabSprite.Height * 2,
            Stretch = Stretch.Fill,
            SnapsToDevicePixels = true,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = wide ? HorizontalAlignment.Left : HorizontalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(crab, BitmapScalingMode.NearestNeighbor);

        Border item;
        TextBlock? title = null, note = null;
        if (!wide)
        {
            item = new Border
            {
                Width = TileWidth,
                Height = RowHeight,
                CornerRadius = new CornerRadius(Ui.RadiusBlock),
                Margin = new Thickness(TileLeft, 1, 0, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = crab,
            };
        }
        else
        {
            title = new TextBlock
            {
                FontSize = 13.5,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
            };
            note = new TextBlock
            {
                FontSize = 12,
                Foreground = Ui.Accent,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(7, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };

            // The crab is wider than an icon: it starts further left, so its middle is where the icons' is.
            crab.Margin = new Thickness(IconLeft + IconSize / 2 - CrabSprite.Width, 0, 0, 0);
            var line = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(crab, Dock.Left);
            DockPanel.SetDock(title, Dock.Left);
            line.Children.Add(crab);
            line.Children.Add(title);
            line.Children.Add(note);

            item = new Border
            {
                Height = RowHeight,
                CornerRadius = new CornerRadius(Ui.RadiusBlock),
                Margin = new Thickness(0, 1, 0, 3),
                Padding = new Thickness(0, 0, 8, 0),
                Child = line,
            };
        }

        item.Background = Ui.AccentWash;
        item.MouseEnter += (_, _) => { item.Background = Ui.AccentTint(64); crab.Source = shut; };
        item.MouseLeave += (_, _) => { item.Background = Ui.AccentWash; crab.Source = open; };

        var host = Bare(item, () =>
        {
            DevLog.Note("ui", "menu: update button pressed");
            if (peek) ClosePeek();
            UpdateAsked?.Invoke();
        });
        if (!peek) AutomationProperties.SetAutomationId(host, "nav.update");
        return new UpdateItem { Host = host, Title = title, Note = note };
    }
}
