using System.Collections.Generic;
using System.Linq;

namespace OctoPreview.Config;

public sealed partial class AppConfig
{
    /// <summary>Copies the active profile's loose values into the live settings.</summary>
    private void Adopt()
    {
        Preview.FrameColour = Active.FrameColour;
        Preview.ActiveColour = Active.ActiveColour;
        Preview.Scale = Active.Scale;
        Preview.Opacity = Active.Opacity;

        // A profile written before it held a stack of its own takes the one in
        // force, which is where the previews already stand.
        if (Active.NewPreviewFlow is { } flow) Preview.NewPreviewFlow = flow;
        if (Active.NewPreviewAnchor is { } anchor) Preview.NewPreviewAnchor = anchor;
    }

    /// <summary>
    /// Writes the live values back into the active profile. Collections need none
    /// of this - the config hands out the profile's own objects - but the three
    /// loose numbers live on <see cref="PreviewSettings"/> and are copied.
    /// </summary>
    private void Capture()
    {
        Active.FrameColour = Preview.FrameColour;
        Active.ActiveColour = Preview.ActiveColour;
        Active.Scale = Preview.Scale;
        Active.Opacity = Preview.Opacity;
        Active.NewPreviewFlow = Preview.NewPreviewFlow;
        Active.NewPreviewAnchor = Preview.NewPreviewAnchor;
    }

    /// <summary>Puts another profile in force. Returns the profile now active.</summary>
    public Profile SwitchTo(string id)
    {
        var next = Profiles.FirstOrDefault(p => p.Id == id);
        if (next is null || ReferenceEquals(next, Active)) return Active;

        Capture();
        Active = next;
        ActiveProfileId = next.Id;
        Adopt();
        return Active;
    }

    /// <summary>
    /// Adds a profile as a copy of the one in force. A variant of the current
    /// setup is what people actually make - starting from an empty screen would
    /// scatter every preview back into the default cascade.
    /// </summary>
    public Profile AddProfile(string name) => CopyProfile(Active, name);

    /// <summary>
    /// Adds a profile as a copy of another - "Duplicate" on a profile that need
    /// not be the one in force. Nothing is switched: the copy waits until it is
    /// made active.
    /// </summary>
    public Profile CopyProfile(Profile source, string name)
    {
        // The one in force holds a few of its values on the live settings.
        if (ReferenceEquals(source, Active)) Capture();

        var copy = new Profile
        {
            Name = name,
            FrameColour = source.FrameColour,
            ActiveColour = source.ActiveColour,
            Scale = source.Scale,
            Opacity = source.Opacity,
            NewPreviewFlow = source.NewPreviewFlow,
            NewPreviewAnchor = source.NewPreviewAnchor,
            Groups = source.Groups.ToList(),
            KeepMirror = source.KeepMirror.ToList(),
            ClientFrameColours = new Dictionary<string, string>(source.ClientFrameColours),
            ClientActiveColours = new Dictionary<string, string>(source.ClientActiveColours),
        };

        foreach (var (key, placement) in source.Placements)
            copy.Placements[key] = placement.Copy();

        foreach (var (key, placement) in source.AccountPlacements)
            copy.AccountPlacements[key] = placement.Copy();

        foreach (var (key, placement) in source.BlankPlacements)
            copy.BlankPlacements[key] = placement.Copy();

        foreach (var (key, placement) in source.CompactPlacements)
            copy.CompactPlacements[key] = placement.Copy();

        foreach (var region in source.PinnedRegions)
            copy.PinnedRegions.Add(region.Copy());

        foreach (var (id, view) in source.GroupViews)
            copy.GroupViews[id] = view.Copy();

        Profiles.Add(copy);
        return copy;
    }

    /// <summary>
    /// Whether a profile uses a group - "works in this profile" - set from the
    /// switch beside the group. The ids keep the order of the groups' own list,
    /// so the hot group stays last.
    /// </summary>
    public void SetGroupInProfile(Profile profile, HotkeyGroup group, bool on)
    {
        profile.Groups.RemoveAll(id => id == group.Id);
        if (on)
        {
            profile.Groups.Add(group.Id);
            var order = CharacterGroups.Select(g => g.Id).ToList();
            profile.Groups.Sort((a, b) => order.IndexOf(a).CompareTo(order.IndexOf(b)));
        }
    }

    /// <summary>
    /// Empties a profile back to how a fresh one starts: no remembered positions,
    /// no crops, no colours, default size and opacity, every rotation ticked.
    /// </summary>
    public void ResetProfile(string id)
    {
        var target = Profiles.FirstOrDefault(p => p.Id == id);
        if (target is null) return;

        target.Placements.Clear();
        target.AccountPlacements.Clear();
        target.BlankPlacements.Clear();
        target.CompactPlacements.Clear();
        target.PinnedRegions.Clear();
        target.ClientFrameColours.Clear();
        target.ClientActiveColours.Clear();
        target.KeepMirror.Clear();
        target.GroupViews.Clear();
        target.FrameColour = PreviewSettings.DefaultBackground;
        target.ActiveColour = PreviewSettings.DefaultActive;
        target.Scale = new PreviewSettings().Scale;
        target.Opacity = new PreviewSettings().Opacity;
        target.NewPreviewFlow = PreviewFlow.Row;
        target.NewPreviewAnchor = PreviewAnchor.TopCentre;
        target.Groups = CharacterGroups.Select(g => g.Id).ToList();

        if (ReferenceEquals(target, Active)) Adopt();
    }

    /// <summary>Removes a profile. The base one and the last one both stay.</summary>
    public bool RemoveProfile(string id)
    {
        if (Profiles.Count < 2) return false;

        var target = Profiles.FirstOrDefault(p => p.Id == id);
        if (target is null || target.Protected) return false;

        Profiles.Remove(target);

        if (ReferenceEquals(target, Active))
        {
            Active = Profiles[0];
            ActiveProfileId = Active.Id;
            Adopt();
        }

        return true;
    }
}
