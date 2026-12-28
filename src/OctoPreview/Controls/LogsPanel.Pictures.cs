using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OctoPreview.Killmails;

namespace OctoPreview.Controls;

/// <summary>
/// The faces and the ships of the logs section (owner, 28.12: "the wall does
/// not look alive"). A pilot of a killmail is drawn by his character id, a
/// ship by its type id - both come from CCP's image server through the same
/// two caches as everywhere else, and only with the pictures switch on. An
/// enemy the logs know by name alone gets his portrait when some kept
/// killmail has him; until then, and without one, his initials.
/// </summary>
public sealed partial class LogsPanel
{
    /// <summary>A face by character id, or by name for the player's own pilot; initials until the portrait comes.</summary>
    private Grid FaceOf(long character, string name, double size)
    {
        var (holder, picture, lamp) = Ui.PilotFace(name, Brushes.Transparent, size);
        lamp.Visibility = Visibility.Collapsed;
        void Put(ImageSource image)
        {
            picture.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            picture.Visibility = Visibility.Visible;
        }
        var kept = character > 0 ? _faces?.Want(character, Put) : _faces?.Want(name, Put);
        if (kept is not null) Put(kept);
        return holder;
    }

    /// <summary>
    /// The ship with its pilot's face on the corner: one picture that says
    /// who and in what. A rat or a structure has no pilot, and is its icon alone.
    /// </summary>
    private FrameworkElement ShipWithFace(long ship, long character, string name, double size)
    {
        var icon = ShipIcon(ship, size);
        if (character <= 0) return icon;

        var badge = Math.Round(size * 0.56);
        var grid = new Grid { Width = size + Math.Round(badge * 0.3), Height = size + Math.Round(badge * 0.2), VerticalAlignment = VerticalAlignment.Center };
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(icon);

        // A ring of the page's own colour, so the face reads as standing on the ship.
        var ring = new Border
        {
            Child = FaceOf(character, name, badge),
            Background = Ui.PageFill,
            CornerRadius = new CornerRadius((badge + 4) / 2),
            Padding = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        grid.Children.Add(ring);
        return grid;
    }

    /// <summary>A picture and the words beside it, as one table cell.</summary>
    private static UIElement WithPicture(FrameworkElement picture, string name, string? under)
    {
        var words = (FrameworkElement)Words(name, under);
        words.VerticalAlignment = VerticalAlignment.Center;
        words.Margin = new Thickness(Ui.Gap2, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(picture);
        row.Children.Add(words);
        return row;
    }

    // ---- who the kept killmails know ----------------------------------------------------

    private int _knownAt = -1;
    private Dictionary<string, long> _knownPilots = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, long> _knownShips = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Names to numbers, out of the kept killmails: the pilots on them and the
    /// ships they flew. Nothing is asked of anybody for this - a name the
    /// killmails do not have stays without a number.
    /// </summary>
    private void Known()
    {
        if (_kills is not { } feed) return;
        var store = feed.Store;
        if (store.Count == _knownAt) return;
        _knownAt = store.Count;
        _knownPilots = new(StringComparer.OrdinalIgnoreCase);
        _knownShips = new(StringComparer.OrdinalIgnoreCase);
        foreach (var kill in store.Kills)
            foreach (var party in kill.Attackers.Append(kill.Victim))
            {
                if (party.Character > 0 && store.NameOf(party.Character) is { } pilot) _knownPilots.TryAdd(pilot, party.Character);
                if (party.Ship > 0 && store.NameOf(party.Ship) is { } ship) _knownShips.TryAdd(ship, party.Ship);
            }
    }

    /// <summary>A pilot's character id by name, when a kept killmail has him; 0 otherwise.</summary>
    private long PilotIdOf(string name)
    {
        Known();
        return _knownPilots.GetValueOrDefault(name);
    }

    /// <summary>A ship's type id by its name, when a kept killmail has one; 0 otherwise.</summary>
    private long ShipIdOf(string name)
    {
        Known();
        return _knownShips.GetValueOrDefault(name);
    }
}
