using System;
using System.Windows.Media;
using OctoPreview.Config;
using OctoPreview.Input;

namespace OctoPreview.Preview;

/// <summary>
/// What a preview wears: its backdrop and active frame (resolved by
/// <see cref="FrameColours"/>, applied here), how solid it is, and which
/// mouse gestures it answers to.
/// </summary>
public sealed partial class PreviewManager
{
    // ---- colours --------------------------------------------------------------

    /// <summary>Which colour a preview wears: the pilot's own, their group's or the global one.</summary>
    public FrameColours Colours { get; }

    /// <summary>Repaints every backdrop and every active frame from the current settings.</summary>
    public void ApplyFrameColours()
    {
        // A group's compact flag is per profile now, so opening or closing its list
        // is part of applying the look - a switch or an edit lands at once, not on
        // the next pulse a second later.
        SyncCompactLists();

        foreach (var tile in _tiles.Values)
        {
            tile.Thumb.SetIdleFrame(Colours.FrameFor(tile.Key));
            tile.Thumb.SetActiveStyle(_config.Preview.ActiveStyle, _config.Preview.ActiveSpeed, _config.Preview.ActiveThickness);
        }

        // The active frame is painted by the tick from whatever the settings say
        // at that moment, so a change lands on the next one - or now.
        Tick();

        Save();
    }

    public void SetGlobalFrameColour(Color colour)
    {
        _config.Preview.FrameColour = ColourText.Describe(colour);
        ApplyFrameColours();
    }

    public void SetGlobalActiveColour(Color colour)
    {
        _config.Preview.ActiveColour = ColourText.Describe(colour);
        ApplyFrameColours();
    }

    public void SetActiveStyle(ActiveFrameStyle style)
    {
        _config.Preview.ActiveStyle = style;
        ApplyFrameColours();
    }

    public void SetActiveSpeed(int speed)
    {
        _config.Preview.ActiveSpeed = Math.Clamp(speed, 1, 100);
        ApplyFrameColours();
    }

    /// <summary>Rounded or square corners on every client preview, at once.</summary>
    public void SetRoundCorners(bool round)
    {
        _config.Preview.RoundCorners = round;
        foreach (var tile in _tiles.Values) tile.Thumb.RoundCorners = round;
        foreach (var list in _lists.Values) list.RoundCorners = round;
        Diagnostics.DevLog.Note("look", $"corners {(round ? "round" : "square")} on {_tiles.Count} previews and {_lists.Count} lists");
    }

    public void SetActiveThickness(int thickness)
    {
        _config.Preview.ActiveThickness = Math.Clamp(thickness, 1, 24);
        ApplyFrameColours();
    }

    /// <summary>Null takes the pilot's own colour away, so the group or the global one shows through.</summary>
    public void SetClientFrameColour(string slot, Color? colour)
    {
        if (AppConfig.IsAccount(slot)) AccountGeometry(slot).FrameColour = colour is { } c ? ColourText.Describe(c) : null;
        else if (colour is null) _config.ClientFrameColours.Remove(slot);
        else _config.ClientFrameColours[slot] = ColourText.Describe(colour);

        ApplyFrameColours();
    }

    public void SetClientActiveColour(string slot, Color? colour)
    {
        if (AppConfig.IsAccount(slot)) AccountGeometry(slot).ActiveColour = colour is { } c ? ColourText.Describe(c) : null;
        else if (colour is null) _config.ClientActiveColours.Remove(slot);
        else _config.ClientActiveColours[slot] = ColourText.Describe(colour);

        ApplyFrameColours();
    }

    // ---- opacity --------------------------------------------------------------

    /// <summary>Pushes one opacity onto every floating preview, live.</summary>
    public void SetPreviewOpacity(byte opacity)
    {
        _config.Preview.Opacity = opacity;
        Save();

        RefreshSkipDim();
    }

    /// <summary>Stepped over by hand in some rotation that holds them (AppConfig.SittingOut).</summary>
    private bool SittingOut(string slot) => _config.SittingOut(slot);

    /// <summary>How faint a dropped preview may get. Roughly a tenth.</summary>
    private const byte DimFloor = 26;

    /// <summary>
    /// How solid a preview should be right now. Somebody sitting out fades to the
    /// share the player set (<see cref="Config.PreviewSettings.SkipOpacity"/>), when
    /// fading is how they want it marked. It never reaches nothing - an invisible
    /// preview is one the player cannot click to put the pilot back - and it never
    /// comes out brighter than the opacity that was asked for, which is what the
    /// floor would otherwise do to an already-faint overlay.
    /// </summary>
    private byte OpacityFor(string slot)
    {
        var normal = _config.Preview.Opacity;
        if (!SittingOut(slot)) return normal;

        return Math.Min(normal, (byte)Math.Max(DimFloor, Math.Floor(normal * SkipShare)));
    }

    /// <summary>What is left of a skipped pilot's preview or line: all of it, unless they fade.</summary>
    private double SkipShare => _config.Preview.SkipFade
        ? Math.Clamp(_config.Preview.SkipOpacity, PreviewSettings.SkipOpacityMin, PreviewSettings.SkipOpacityMax) / 100.0
        : 1;

    /// <summary>Fades, crosses and strikes through a tile whose pilot is out of the rotation, as the settings say, or takes it all off.</summary>
    private void DressSkipped(Tile tile)
    {
        var skipped = SittingOut(tile.Key);
        tile.Thumb.ThumbnailOpacity = OpacityFor(tile.Key);
        tile.Thumb.SetSittingOut(skipped && _config.Preview.SkipCross);
        tile.Thumb.StruckLetters = skipped && _config.Preview.SkipStrike ? EffectiveLabel(tile.Key, tile.Character).Length : 0;
    }

    /// <summary>How a skipped pilot is marked was changed: every preview and line shows it at once.</summary>
    public void ApplySkipLook()
    {
        var p = _config.Preview;
        Diagnostics.DevLog.Note("look", $"skipped: fade {(p.SkipFade ? p.SkipOpacity + "%" : "off")}, cross {p.SkipCross}, name struck {p.SkipStrike}");
        Save();
        RefreshSkipDim();
    }

    /// <summary>Re-reads who is sitting out and marks them, on the previews and in the lists.</summary>
    public void RefreshSkipDim()
    {
        foreach (var tile in _tiles.Values)
            DressSkipped(tile);

        PaintCompactLists(DateTime.UtcNow);
    }

    // ---- gestures -------------------------------------------------------------

    /// <summary>Raised when a preview is asked to drop its pilot from the rotation.</summary>
    public event Action<string>? SkipRequested;

    /// <summary>Raised when a preview was asked to join or leave the hot group.</summary>
    public event Action<string>? HotRequested;

    /// <summary>
    /// The skip gesture, but only when it is a mouse one. A keyboard gesture is
    /// registered globally instead and never reaches a preview, so handing it to
    /// one would mean two things listening for the same key.
    /// </summary>
    private Gesture MouseSkipGesture()
    {
        if (!_config.Preview.SkipGestureEnabled) return Gesture.None;

        var gesture = Gesture.Parse(_config.Preview.SkipGesture);
        return gesture.IsMouse ? gesture : Gesture.None;
    }

    /// <summary>Pushes the configured gesture to every preview.</summary>
    private Gesture MouseHotGesture()
    {
        if (!_config.Preview.HotGestureEnabled) return Gesture.None;

        var gesture = Gesture.Parse(_config.Preview.HotGesture);
        return gesture.IsMouse ? gesture : Gesture.None;
    }

    /// <summary>Pushes both configured gestures to every preview.</summary>
    public void ApplyGestures()
    {
        var skip = MouseSkipGesture();
        var hot = MouseHotGesture();

        foreach (var tile in _tiles.Values)
        {
            tile.Thumb.SkipGesture = skip;
            tile.Thumb.HotGesture = hot;
        }

        // A group shown as a list answers to the same hand as one shown as
        // tiles. Changing the gesture with a list open has to reach it, or the
        // setting would be true of half the groups on screen.
        foreach (var list in _lists.Values)
        {
            list.SkipGesture = skip;
            list.HotGesture = hot;
        }
    }
}
