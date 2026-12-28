using System;
using System.Collections.Generic;
using System.Windows.Media;
using OctoPreview.Config;

namespace OctoPreview.Preview;

/// <summary>
/// Which colour a preview wears.
///
/// Most specific first: the pilot's own colour, their account's, the colour of
/// the first group they belong to, then the global one. That order is what makes
/// "logi are yellow, damage is red, except the scout who is green" expressible
/// without repeating yourself. The global level is always set, so there is
/// always an answer; a transparent answer means no backdrop at all.
///
/// Above all three sits a group that has been told its colour wins. Nobody
/// guesses that a group beats a personal choice, which is exactly why it is
/// a tick somebody has to put there, on the group, where it can be seen.
///
/// There are two such colours per preview and they resolve the same way: the
/// backdrop - the band around the picture - and the frame of the client in
/// front. Everything here reads the settings and changes nothing.
/// </summary>
public sealed class FrameColours
{
    private readonly AppConfig _config;

    public FrameColours(AppConfig config) => _config = config;

    /// <summary>The backdrop a pilot's preview wears.</summary>
    public Color FrameFor(string? slot) =>
        Resolve(slot, OwnFrame, GroupFrame, InheritedFrame);

    /// <summary>The frame a pilot's preview wears while their client is in front.</summary>
    public Color ActiveFor(string? slot) =>
        Resolve(slot, OwnActive, GroupActive, InheritedActive);

    /// <summary>The pilot's own backdrop, or null when they have none and inherit.</summary>
    public Color? OwnFrame(string slot) =>
        ColourText.Parse(AppConfig.IsAccount(slot) ? _config.Active.AccountPlacements.GetValueOrDefault(slot)?.FrameColour
            : _config.ClientFrameColours.GetValueOrDefault(slot));

    /// <summary>The pilot's own active frame, or null when they have none and inherit.</summary>
    public Color? OwnActive(string slot) =>
        ColourText.Parse(AppConfig.IsAccount(slot) ? _config.Active.AccountPlacements.GetValueOrDefault(slot)?.ActiveColour
            : _config.ClientActiveColours.GetValueOrDefault(slot));

    /// <summary>The group forcing this pilot's backdrop, or null when nobody is.</summary>
    public HotkeyGroup? BackdropForcedBy(string slot) => Overriding(slot, GroupFrame)?.From;

    /// <summary>The group forcing this pilot's active frame, or null when nobody is.</summary>
    public HotkeyGroup? RingForcedBy(string slot) => Overriding(slot, GroupActive)?.From;

    /// <summary>The backdrop a pilot would inherit, and from which group - null for the global one.</summary>
    public (Color Colour, HotkeyGroup? From) InheritedFrame(string slot) =>
        SharedFrame(slot) is { } shared ? (shared, null)
            : Inherited(slot, GroupFrame, _config.Preview.FrameColour, PreviewSettings.DefaultBackground);

    /// <summary>The active frame a pilot would inherit, and from which group - null for the global one.</summary>
    public (Color Colour, HotkeyGroup? From) InheritedActive(string slot) =>
        SharedActive(slot) is { } shared ? (shared, null)
            : Inherited(slot, GroupActive, _config.Preview.ActiveColour, PreviewSettings.DefaultActive);

    internal Color? SharedFrame(string slot) =>
        _config.SharedPlacementKey(slot) is { } account ? OwnFrame(account) : null;

    internal Color? SharedActive(string slot) =>
        _config.SharedPlacementKey(slot) is { } account ? OwnActive(account) : null;

    // A group's colours are the active profile's, so they are asked of the
    // settings rather than read off the group.
    private string GroupFrame(HotkeyGroup group) => _config.GroupFrameColour(group);
    private string GroupActive(HotkeyGroup group) => _config.GroupActiveColour(group);

    private Color Resolve(string? slot, Func<string, Color?> own, Func<HotkeyGroup, string> ofGroup,
                          Func<string, (Color Colour, HotkeyGroup? From)> inherited)
    {
        if (Overriding(slot, ofGroup) is { } forced) return forced.Colour;

        if (!string.IsNullOrEmpty(slot) && own(slot) is { } mine)
            return mine;

        return inherited(slot ?? "").Colour;
    }

    /// <summary>
    /// The group whose colour beats this pilot's own, if any. First in the list
    /// when several claim it - the same rule the ordinary inheritance uses, so
    /// there is one order to learn rather than two.
    /// </summary>
    private (Color Colour, HotkeyGroup From)? Overriding(string? slot, Func<HotkeyGroup, string> ofGroup)
    {
        if (string.IsNullOrEmpty(slot)) return null;

        foreach (var group in _config.CharacterGroups)
        {
            if (!group.ColourOverridesMembers) continue;

            var theirs = ofGroup(group);
            if (theirs.Length == 0) continue;
            if (!_config.HoldsPilot(group, slot)) continue;
            if (ColourText.Parse(theirs) is { } colour) return (colour, group);
        }

        return null;
    }

    /// <summary>
    /// What a pilot gets when they have no colour of their own: the first
    /// coloured group holding them, else the global one. The group is named so
    /// the settings page can say where the colour is coming from.
    /// </summary>
    private (Color Colour, HotkeyGroup? From) Inherited(string? slot, Func<HotkeyGroup, string> ofGroup,
                                                        string global, string fallback)
    {
        if (!string.IsNullOrEmpty(slot))
        {
            foreach (var group in _config.CharacterGroups)
            {
                var theirs = ofGroup(group);
                if (theirs.Length == 0) continue;
                if (!_config.HoldsPilot(group, slot)) continue;
                if (ColourText.Parse(theirs) is { } colour) return (colour, group);
            }
        }

        return (ColourText.Parse(global) ?? ColourText.Parse(fallback) ?? Colors.Transparent, null);
    }
}
