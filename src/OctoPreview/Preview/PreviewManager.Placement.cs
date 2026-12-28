using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Preview;

/// <summary>
/// Where each preview stands and how big it is: the stack for previews nobody
/// has arranged, the remembered places of the ones somebody has, the size dial
/// and the name on the strip. The arithmetic is <see cref="StackLayout"/>'s;
/// this is its application to the tiles on screen.
/// </summary>
public sealed partial class PreviewManager
{
    // ---- the stack ------------------------------------------------------------

    private bool CustomStack => _config.Preview.NewPreviewAnchor == PreviewAnchor.Custom;

    /// <summary>Raised when a drag switched the stack to its custom position, so the settings page can show it.</summary>
    public event Action? StackChanged;

    /// <summary>
    /// The nameless windows, numbered in launch order. The number is the only
    /// identity a login screen has, so it is what the caption shows, what the
    /// rotation steps through, and what a custom place is filed under.
    /// </summary>
    private Dictionary<IntPtr, int> BlankOrdinals()
    {
        var ordinal = new Dictionary<IntPtr, int>();
        foreach (var blank in _tiles.Values
                     .Where(t => t.Key.Length == 0)
                     .OrderBy(t => t.StartedAt).ThenBy(t => t.ProcessId))
            ordinal[blank.Handle] = ordinal.Count + 1;
        return ordinal;
    }

    /// <summary>
    /// Puts every preview that has no place of its own where the settings say
    /// the stack goes, in launch order. Dragged and remembered ones are left
    /// alone; the stack is only for the ones nobody has arranged.
    ///
    /// In the custom position a nameless window whose number has a saved place
    /// goes there; everything else flows on from window 1's place, each in the
    /// slot its number says, so a window that was dragged aside leaves a gap
    /// rather than shifting the ones after it.
    ///
    /// None of them is put on a preview that has a place of its own: a taken
    /// place sends it to the next free cell (see <see cref="FreePlaces"/>).
    /// </summary>
    public void LayoutUnplaced() => LayoutUnplaced(dropped: null);

    /// <param name="dropped">The preview the hand has just let go of: it stays where it was put, whatever is under it.</param>
    private void LayoutUnplaced(Tile? dropped)
    {
        // A login window put somewhere by hand yields to a pilot whose place
        // that is: the pilot's is in the profile, the window's lasts a login.
        var pilots = _tiles.Values.Where(t => t.Placed && t.Key.Length > 0 && !t.Thumb.IsDragging).Select(Standing).ToList();
        foreach (var tile in _tiles.Values)
            if (tile.Placed && tile.Key.Length == 0 && tile != dropped && !tile.Thumb.IsDragging && !FreePlaces.Free(Standing(tile), pilots))
                tile.Placed = false;

        var ordered = _tiles.Values
            .OrderBy(t => t.StartedAt)
            .ThenBy(t => t.ProcessId)
            .ToList();

        var ordinals = BlankOrdinals();

        var subjects = ordered
            .Select(t => new PlacementSubject(
                t.Handle, t.Placed, t.Thumb.IsDragging,
                ordinals.TryGetValue(t.Handle, out var n) ? n : null))
            .ToList();

        var decisions = PlacementPolicy.Decide(subjects, CustomStack, _config.BlankPlacements);

        // Nothing loose, nothing to move - and in particular no reason to work
        // out a base point, which writes one down the first time it is asked.
        if (!decisions.Any(d => d.Source is PlacementSource.AnchorSlot or PlacementSource.CustomSlot
                                                or PlacementSource.SavedNumber))
            return;

        var loose = ordered.Where((_, i) => decisions[i].Source is not
            (PlacementSource.Dragging or PlacementSource.OwnPlace)).ToList();

        var width = loose.Max(t => t.Thumb.Width);
        var height = loose.Max(t => t.Thumb.Height);

        Point? origin = decisions.Any(d => d.Source == PlacementSource.CustomSlot) ? BlankBase() : null;

        var taken = ordered.Where((_, i) => decisions[i].Source == PlacementSource.OwnPlace).Select(Standing).ToList();
        var block = CustomStack ? null
            : FreePlaces.InBlock(loose.Count, new Size(width, height), taken, (i, count) => Slot(i, count, width, height, null));

        var wishes = new List<Rect>(loose.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var decision = decisions[i];
            var at = decision.Source switch
            {
                PlacementSource.SavedNumber => decision.At,
                PlacementSource.AnchorSlot  => block?[decision.Index] ?? Slot(decision.Index, decision.Count, width, height, null),
                PlacementSource.CustomSlot  => Slot(decision.Index, decision.Count, width, height, origin),
                _                           => (Point?)null,
            };
            if (at is { } point) wishes.Add(new Rect(point, new Size(ordered[i].Thumb.Width, ordered[i].Thumb.Height)));
        }

        // The block has been fitted into the gaps as one; what is settled one by
        // one is the custom position, where every number has a wish of its own.
        var places = CustomStack ? FreePlaces.Settle(taken, wishes, Cells(width, height, origin)) : wishes.Select(w => w.TopLeft).ToArray();

        for (var i = 0; i < loose.Count; i++)
        {
            var thumb = loose[i].Thumb;
            if (thumb.Left == places[i].X && thumb.Top == places[i].Y) continue;

            if (Diagnostics.DevLog.Enabled && places[i] != wishes[i].TopLeft)
                Diagnostics.DevLog.Note("place", $"{Diagnostics.WindowFacts.Hex(loose[i].Handle)} {(ordinals.TryGetValue(loose[i].Handle, out var number) ? $"login {number}" : "a pilot with no place")}: " +
                                                 $"{wishes[i].Left:0},{wishes[i].Top:0} is taken -> {places[i].X:0},{places[i].Y:0}");
            thumb.Left = places[i].X;
            thumb.Top = places[i].Y;
        }
    }

    private static Rect Standing(Tile tile) => new(tile.Thumb.Left, tile.Thumb.Top, tile.Thumb.Width, tile.Thumb.Height);

    /// <summary>
    /// Where a preview may stand when its own place is taken, best first: the
    /// cells the login windows were laid out in, then the cells of the pilots
    /// who are not here - together the grid the player has made - and only then
    /// new ones, on from the base point and, when that runs off the screen,
    /// from the corner of it.
    /// </summary>
    private IEnumerable<Point> Cells(double width, double height, Point? origin)
    {
        static IEnumerable<Point> Reading(IEnumerable<PreviewPlacement> places) =>
            places.Where(p => p.Positioned).Select(p => new Point(p.Left, p.Top)).Distinct().OrderBy(p => p.Y).ThenBy(p => p.X);

        var desktop = Desktop();
        foreach (var cell in Reading(_config.BlankPlacements.Values)
                     .Concat(Reading(_config.Active.AccountPlacements.Values.Concat(_config.Placements.Values))))
            if (StackLayout.OnScreen(cell, width, height, desktop) == cell) yield return cell;

        const int Slots = 200;
        var work = SystemParameters.WorkArea;
        foreach (var start in new[] { origin, new Point(work.Left + StackLayout.Edge, work.Top + StackLayout.Edge) })
            if (start is { } from)
                for (var i = 0; i < Slots; i++)
                {
                    var slot = Slot(i, i + 1, width, height, from);
                    if (desktop.Contains(new Rect(slot, new Size(width, height)))) yield return slot;
                }
    }

    /// <summary>
    /// Where the custom stack starts: window 1's saved place. The first time the
    /// custom position is chosen there is none, so wherever window 1 happens to
    /// be right now becomes it - and is written down, or the base would be lost
    /// on restart and the stack would come back at the screen's corner.
    /// </summary>
    private Point BlankBase()
    {
        if (_config.BlankPlacements.TryGetValue("1", out var saved)) return new Point(saved.Left, saved.Top);

        var work = SystemParameters.WorkArea;
        var first = _tiles.Values
            .Where(t => t.Key.Length == 0)
            .OrderBy(t => t.StartedAt).ThenBy(t => t.ProcessId)
            .FirstOrDefault();

        var origin = first is null
            ? new Point(work.Left + StackLayout.Edge, work.Top + StackLayout.Edge)
            : new Point(first.Thumb.Left, first.Thumb.Top);

        _config.BlankPlacements["1"] = new PreviewPlacement { Left = origin.X, Top = origin.Y, Positioned = true };
        Save();
        return origin;
    }

    /// <summary>Where the n-th of <paramref name="count"/> loose previews goes; see <see cref="StackLayout.Slot"/>.</summary>
    private Point Slot(int index, int count, double width, double height, Point? origin) =>
        StackLayout.Slot(index, count, width, height, origin,
            _config.Preview.NewPreviewFlow, _config.Preview.NewPreviewAnchor, SystemParameters.WorkArea);

    /// <summary>A remembered place, brought back onto the desktop if the desktop has changed under it; see <see cref="StackLayout.OnScreen"/>.</summary>
    private static Point OnScreen(PreviewPlacement saved, ThumbnailWindow window) =>
        StackLayout.OnScreen(new Point(saved.Left, saved.Top), window.Width, window.Height, Desktop());

    /// <summary>The rectangle every monitor fits in, as it is now.</summary>
    private static Rect Desktop() =>
        new(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

    /// <summary>
    /// After the desk changed under the tool - a wake, an unlock, a monitor gone,
    /// a new scale: every mirror registered again with DWM, which can come back
    /// from any of those with a thumbnail that draws nothing, and every window
    /// brought back onto a screen that still exists. The remembered places are
    /// not touched: when the monitor comes back, so do the windows.
    /// </summary>
    public void Recover()
    {
        if (Held) return;

        var desktop = Desktop();

        foreach (var tile in _tiles.Values)
        {
            tile.Thumb.Reattach();
            Bring(tile.Thumb, desktop);
        }

        foreach (var (_, window) in _pinned)
        {
            window.Reattach();
            Bring(window, desktop);
        }

        foreach (var list in _lists.Values)
        {
            var home = StackLayout.OnScreen(new Point(list.Left, list.Top), list.ActualWidth, list.ActualHeight, desktop);
            if (home.X != list.Left || home.Y != list.Top) { list.Left = home.X; list.Top = home.Y; }
        }

        _peek?.Hide();
    }

    private static void Bring(Window window, Rect desktop)
    {
        var home = StackLayout.OnScreen(new Point(window.Left, window.Top), window.Width, window.Height, desktop);
        if (home.X != window.Left || home.Y != window.Top) { window.Left = home.X; window.Top = home.Y; }
    }

    // ---- remembered places ----------------------------------------------------

    private PreviewPlacement Placement(string key)
    {
        if (_config.Placements.TryGetValue(key, out var existing)) return existing;

        var created = new PreviewPlacement();
        _config.Placements[key] = created;
        return created;
    }

    private PreviewPlacement Geometry(string pilot)
    {
        if (AppConfig.IsAccount(pilot)) return AccountGeometry(pilot);
        if (_config.PositionAccount(pilot) is not { } account) return Placement(pilot);
        return AccountGeometry(account);
    }

    private PreviewPlacement AccountGeometry(string account)
    {
        var placements = _config.Active.AccountPlacements;
        if (!placements.TryGetValue(account, out var saved))
            placements[account] = saved = new PreviewPlacement();
        return saved;
    }

    private void SavePlacement(Tile tile)
    {
        tile.Placed = true;

        if (tile.Key.Length == 0)
        {
            // A window nobody has logged into yet has no name to file the
            // position under, but it has a number, and that is enough: the place
            // is kept for whichever window is that number next time.
            if (!BlankOrdinals().TryGetValue(tile.Handle, out var number)) return;

            // Dragging one of them is the decision to arrange them by hand, so
            // the stack switches to the custom position by itself. The rest keep
            // their spots: the base is window 1's place, which is where the
            // row or column already started.
            if (!CustomStack)
            {
                _config.Preview.NewPreviewAnchor = PreviewAnchor.Custom;
                StackChanged?.Invoke();
            }

            _config.BlankPlacements[number.ToString()] = new PreviewPlacement
            {
                Left = tile.Thumb.Left,
                Top = tile.Thumb.Top,
                Positioned = true,
            };
            Save();
            LayoutUnplaced(tile);
            return;
        }

        var placement = Geometry(tile.Key);
        placement.Left = tile.Thumb.Left;
        placement.Top = tile.Thumb.Top;
        placement.Positioned = true;
        placement.Visible = tile.Thumb.Visibility == Visibility.Visible;
        Save();
    }

    /// <summary>Whether a pilot's preview stands where it was put by hand, rather than in the stack.</summary>
    public bool HasOwnPlace(string slot) =>
        slot.Length > 0 && _config.SavedGeometry(slot) is { Positioned: true };

    /// <summary>
    /// "Arrange automatically": the pilot's preview gives up the place it was
    /// dragged to and goes back into the stack with the others. Its caption,
    /// size and colours are untouched.
    /// </summary>
    public void ReturnToStack(string slot)
    {
        var account = AppConfig.IsAccount(slot) ? slot : _config.PositionAccount(slot);
        if (account is not null)
        {
            ReturnToStack(_config.Active.AccountPlacements.GetValueOrDefault(account), tile => _config.PositionAccount(tile.Key) == account);
            return;
        }
        ReturnToStack(_config.SavedGeometry(slot), tile => tile.Key.Equals(slot, StringComparison.OrdinalIgnoreCase));
    }

    private void ReturnToStack(PreviewPlacement? saved, Func<Tile, bool> matches)
    {
        if (saved is not { Positioned: true }) return;
        saved.Positioned = false;

        foreach (var tile in _tiles.Values)
            if (matches(tile)) tile.Placed = false;

        Save();
        LayoutUnplaced();
    }

    internal bool OverridesAccountPosition(string pilot) =>
        _config.Placements.GetValueOrDefault(pilot)?.OverrideAccountPosition == true;

    internal void SetPilotPositionOverride(string pilot, bool own)
    {
        if (OverridesAccountPosition(pilot) == own) return;
        var previous = _config.SavedGeometry(pilot);
        var personal = Placement(pilot);
        if (own && !personal.Positioned && previous is { Positioned: true } shared)
        {
            personal.Left = shared.Left;
            personal.Top = shared.Top;
            personal.Positioned = true;
        }
        personal.OverrideAccountPosition = own;

        var saved = _config.SavedGeometry(pilot);
        foreach (var tile in _tiles.Values.Where(tile => tile.Key.Equals(pilot, StringComparison.OrdinalIgnoreCase)))
        {
            tile.Placed = saved is { Positioned: true };
            if (saved is not { Positioned: true }) continue;
            var home = OnScreen(saved, tile.Thumb);
            tile.Thumb.Left = home.X;
            tile.Thumb.Top = home.Y;
        }
        LayoutUnplaced();
        Save();
    }

    /// <summary>
    /// Puts every preview where the profile in force says it belongs, at the size,
    /// colour and opacity that profile carries, and rebuilds its crops.
    ///
    /// A preview whose pilot the new profile has never heard of is left exactly
    /// where it is rather than thrown back into the default cascade: the player
    /// switched profile, they did not ask to lose a window.
    /// </summary>
    public void ApplyProfile()
    {
        foreach (var tile in _tiles.Values)
        {
            if (tile.Key.Length == 0) continue;
            var account = _config.SharedPlacementKey(tile.Key);
            if (tile.AccountPlacement is not null || account is not null) tile.Placed = false;
            tile.AccountPlacement = account;
            if (_config.SavedGeometry(tile.Key) is not { Positioned: true } saved) continue;

            var home = OnScreen(saved, tile.Thumb);
            tile.Thumb.Left = home.X;
            tile.Thumb.Top  = home.Y;
            tile.Placed = true;
        }

        foreach (var tile in _tiles.Values)
            tile.Thumb.Caption = EffectiveLabel(tile.Key, tile.Character);

        ApplySizes();
        ApplyFrameColours();
        RefreshSkipDim();
        RebuildPinnedRegions();
    }

    // ---- size and name --------------------------------------------------------

    /// <summary>Per-pilot dial when one is set, global dial otherwise.</summary>
    public int EffectiveScale(string slot) =>
        SavedScale(slot) ?? _config.Preview.Scale;

    public bool HasClientScale(string slot) => SavedScale(slot) is not null;

    private int? SavedScale(string slot)
    {
        var account = AppConfig.IsAccount(slot) ? slot : _config.ScaleAccount(slot);
        return account is not null ? _config.Active.AccountPlacements.GetValueOrDefault(account)?.Scale
            : _config.Placements.GetValueOrDefault(slot)?.Scale;
    }

    internal bool HasOwnEditorScale(string slot) => _config.SharedPlacementKey(slot) is not null
        ? _config.Placements.GetValueOrDefault(slot)?.OverrideAccountScale == true
        : HasClientScale(slot);

    public void SetGlobalScale(int scale)
    {
        _config.Preview.Scale = Math.Clamp(scale, PreviewSettings.MinScale, PreviewSettings.MaxScale);
        ApplySizes();
        Save();
    }

    /// <summary>
    /// A size for the scope the floating preview uses, or null to follow the global dial.
    ///
    /// A size that lands back on the global one is not a size of their own: the
    /// wheel goes both ways, and somebody who nudged a preview and nudged it
    /// back has not asked for anything. It used to leave "own size" on the card
    /// and the preview pinned to a number that merely happened to match - so
    /// the next change of the global dial moved every other preview and left
    /// that one behind, for no reason anybody could see.
    /// </summary>
    public void SetClientScale(string slot, int? scale)
    {
        var account = AppConfig.IsAccount(slot) ? slot : _config.ScaleAccount(slot);
        SetGeometryScale(account is not null ? AccountGeometry(account) : Placement(slot), scale);
    }

    internal void SetEditorScale(string slot, int? scale)
    {
        var placement = AppConfig.IsAccount(slot) ? AccountGeometry(slot) : Placement(slot);
        var inheritsAccount = _config.SharedPlacementKey(slot) is not null;
        if (inheritsAccount) placement.OverrideAccountScale = scale.HasValue;
        if (scale is { } value)
            placement.Scale = Math.Clamp(value, PreviewSettings.MinScale, PreviewSettings.MaxScale);
        else if (!inheritsAccount)
            placement.Scale = null;
        ApplySizes();
        Save();
    }

    private void SetGeometryScale(PreviewPlacement placement, int? scale)
    {
        var wanted = scale.HasValue
            ? Math.Clamp(scale.Value, PreviewSettings.MinScale, PreviewSettings.MaxScale)
            : (int?)null;

        placement.Scale = wanted == _config.Preview.Scale && !placement.OverrideAccountScale ? null : wanted;

        ApplySizes();
        Save();
    }

    /// <summary>
    /// Resizes every preview to its dial. Height comes from the client's real
    /// aspect ratio rather than a stored number, so a preview is never stretched
    /// and never has to be re-tuned when the client window changes shape.
    /// </summary>
    public void ApplySizes()
    {
        foreach (var tile in _tiles.Values)
        {
            var width = PreviewSettings.WidthForScale(EffectiveScale(tile.Key));

            var source = tile.Thumb.QuerySourceSize();
            var aspect = source is { cx: > 0, cy: > 0 }
                ? (double)source.Value.cx / source.Value.cy
                : DefaultAspect;

            tile.Thumb.Width = width;
            tile.Thumb.Height = tile.Thumb.HeightForWidth(width, aspect);
            tile.Thumb.UpdateThumbnail();
        }

        // The stack's spacing follows the size of what is in it.
        LayoutUnplaced();
    }

    internal string? OwnPreviewLabel(string key) => AppConfig.IsAccount(key)
        ? _config.Active.AccountPlacements.GetValueOrDefault(key)?.Label
        : _config.Placements.GetValueOrDefault(key)?.Label;

    internal string? InheritedPreviewLabel(string pilot) =>
        _config.SharedPlacementKey(pilot) is { } account ? OwnPreviewLabel(account) : null;

    /// <summary>
    /// Custom label when one is set, otherwise whoever is flying the slot right now.
    /// A slot with nobody logged in still needs to say something.
    /// </summary>
    public string EffectiveLabel(string slot, string currentCharacter)
    {
        var label = OwnPreviewLabel(slot);
        if (!string.IsNullOrWhiteSpace(label)) return label;
        var shared = InheritedPreviewLabel(slot);
        if (!string.IsNullOrWhiteSpace(shared)) return shared;

        if (!string.IsNullOrWhiteSpace(currentCharacter)) return currentCharacter;

        // Nobody is flying it. Naming the pilot it belongs to anyway is the point:
        // on a screen of identical character screens, that name is the only way to
        // tell which window wants which login.
        return string.IsNullOrWhiteSpace(slot) ? L.T("SlotEmpty") : L.T("SlotLoggedOut", slot);
    }

    /// <summary>Pass null or blank to fall back to the character name.</summary>
    public void SetClientLabel(string slot, string? label)
    {
        var account = AppConfig.IsAccount(slot);
        var placement = account ? AccountGeometry(slot) : Placement(slot);
        placement.Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim();

        foreach (var tile in _tiles.Values)
            if (account ? _config.SharedPlacementKey(tile.Key) == slot : tile.Key.Equals(slot, StringComparison.OrdinalIgnoreCase))
                tile.Thumb.Caption = EffectiveLabel(tile.Key, tile.Character);

        Save();
    }
}
