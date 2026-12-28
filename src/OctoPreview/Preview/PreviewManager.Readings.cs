using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using OctoPreview.Alerts;
using OctoPreview.Clients;
using OctoPreview.Config;
using OctoPreview.Localization;

namespace OctoPreview.Preview;

/// <summary>
/// What a tile says about its pilot besides the picture: the readings in the
/// corner and the wash they paint, the name strip with the system and the
/// numbers, and the word for a window that is not simply fine.
/// </summary>
public sealed partial class PreviewManager
{
    /// <summary>Where the readings come from. Set by the host; null means no readings.</summary>
    public LiveStats? Stats { get; set; }

    /// <summary>Where the pilots are. Set by the host; null means the system label is off.</summary>
    public Clients.LocationTracker? Location { get; set; }

    /// <summary>Where a reading goes: on the preview, in the name bar, on a compact line.</summary>
    internal enum Surface { Tile, Caption, Compact }

    private static bool On(ReadingShow row, Surface surface) => surface switch
    {
        Surface.Tile => row.Tile,
        Surface.Caption => row.Caption,
        _ => row.Compact,
    };

    /// <summary>The readings a pilot has this second that this surface shows. Zero for what it does not.</summary>
    private IncomingRates ReadingsFor(string character, DateTime now, Surface surface)
    {
        if (Stats is null || character.Length == 0) return default;

        var settings = _config.Readings;
        return Stats.Rates(character, now).Only(kind => On(settings.Row(kind), surface));
    }

    /// <summary>Whether a surface shows any of the incoming readings - the ones the scales weigh.</summary>
    private bool ShowsIncoming(Surface surface)
    {
        var s = _config.Readings;
        return On(s.Row(ReadingKind.Pvp), surface) || On(s.Row(ReadingKind.Pve), surface) || On(s.Row(ReadingKind.Heal), surface);
    }

    private readonly Dictionary<string, Color?> _parsedColours = new();

    /// <summary>A reading's colour: the player's own, or the built-in one. What every surface writes readings in.</summary>
    private Color ReadingColour(ReadingKind kind)
    {
        var text = _config.Readings.Row(kind).Colour;
        if (text.Length == 0) return IncomingColours.Of(kind);

        if (!_parsedColours.TryGetValue(text, out var colour))
        {
            try { colour = (Color)ColorConverter.ConvertFromString(text); }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); colour = null; }
            _parsedColours[text] = colour;
        }
        return colour ?? IncomingColours.Of(kind);
    }

    /// <summary>
    /// The pilot's true smoothed rates, whatever is ticked for display - what
    /// the balance and the bars weigh. The scale reads all the damage against
    /// all the reps; the three switches only choose which numbers are written.
    /// </summary>
    private IncomingRates TrueRatesFor(string character, DateTime now) =>
        Stats is null || character.Length == 0 ? default : Stats.Rates(character, now);

    /// <summary>The meter as a shape for a pilot, or null: the model is plain numbers, or nothing is coming in.</summary>
    private Controls.MeterReading? MeterFor(string character, DateTime now)
    {
        var settings = _config.Readings;
        if (settings.Model == MeterModel.Numbers) return null;

        // Incoming only: the shape says whether the pilot is holding, and what
        // they put out has no side of the scales to sit on.
        var rates = TrueRatesFor(character, now);
        return rates.InQuiet
            ? null
            : new Controls.MeterReading(settings.Model, rates.Dps, rates.HealPs, rates.Net, settings.FullScale, rates.PvpDps > 0);
    }

    /// <summary>Writes down what the tile's corner and foot say this second, without painting them.</summary>
    private void ReadMeter(Tile tile, DateTime now)
    {
        tile.Readings = ReadingsFor(tile.Character, now, Surface.Tile);
        tile.Meter = ShowsIncoming(Surface.Tile) ? MeterFor(tile.Character, now) : null;
    }

    /// <summary>
    /// Whether what is coming in on the pilot, as the tile shows it, still has
    /// something to show - so a picture already away stays away. Read fresh,
    /// not from the second's snapshot, so the picture returns on the beat the
    /// meter winds down.
    /// </summary>
    private bool ReadingHolds(Tile tile, DateTime now)
    {
        var incoming = ReadingsFor(tile.Character, now, Surface.Tile);
        return PictureGate.ReadingHolds(incoming.Dps + incoming.HealPs, _config.Readings.FullScale);
    }

    private static IEnumerable<string> Words(IncomingRates rates) => ReadingText.Words(rates).Select(w => w.Text);

    /// <summary>
    /// The readings on the picture: the numbers in its corner, the shape along
    /// its foot when the model asks for one, and - when asked - a wash in
    /// proportion, red with the damage, green with the reps, half strength at
    /// the full-scale figure and never past it, so a tile under fire is
    /// unmistakable and still a picture. Once a second, from the tick; the
    /// animation reuses the corner text and the shape between ticks.
    /// </summary>
    private void ApplyReading(Tile tile, DateTime now)
    {
        ReadMeter(tile, now);
        PaintReading(tile);
    }

    /// <summary>
    /// Paints what the tick last read - the corner, the shape and the wash -
    /// without reading again. The pulse paints a tile with nothing lit this
    /// way, so between two ticks it shows the same wash the tick put there:
    /// clearing it on every beat instead flashed the tint for one frame a
    /// second while a picture waited to come back.
    /// </summary>
    private void PaintReading(Tile tile)
    {
        var settings = _config.Readings;
        var rates = tile.Readings;

        if (!settings.Tint || rates.InQuiet)
        {
            tile.Thumb.SetOverlay(null, 0, null, tile.Readings, tile.Meter);
            return;
        }

        // Whichever is larger paints; the other is in the numbers anyway.
        var (colour, rate) = rates.Dps >= rates.HealPs
            ? (rates.PvpDps > 0 ? IncomingColours.Pvp : IncomingColours.Pve, rates.Dps)
            : (IncomingColours.Heal, rates.HealPs);

        var full = Math.Max(1.0, settings.FullScale);
        tile.Thumb.SetOverlay(colour, Math.Clamp(rate / full * 0.5, 0.08, 0.5), null, tile.Readings, tile.Meter);
    }

    /// <summary>
    /// The solar system to show for a pilot on a given surface, or "" when it
    /// should not be shown: the label is off, this surface is not picked, an alert
    /// is on the same spot and the player asked to stand the system down for it,
    /// the system is not known yet, or it is the after-a-jump mode and the jump has
    /// aged out. The three surfaces share this one rule.
    /// </summary>
    private HashSet<string> _lastAstray = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The pilots in the game who are not where their fleet is. The fleets are
    /// who travels together - pilots who shared a system lately - not the
    /// groups, which are rotations. See FleetSpread.
    /// </summary>
    private HashSet<string> Astray(IReadOnlyList<EveClient> clients, DateTime now)
    {
        if (Location is null) return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var location = Location;
        bool Lately(string a, string b) => location.LastTogether(a, b, now) is { } at && now - at <= FleetSpread.TogetherLately;

        var pilots = clients.Where(c => c.HasCharacter).Select(c => c.EffectiveCharacter);
        var fleets = FleetSpread.Together(pilots, Lately);
        var astray = FleetSpread.Astray(fleets, location.SystemOf, Lately);

        if (!astray.SetEquals(_lastAstray))
        {
            // The fleets as they were judged, so a line of the wrong colour can be
            // read back: who was counted with whom, and where each of them was.
            var judged = string.Join(" | ", fleets.Where(f => f.Count > 1).Select(f =>
                string.Join(", ", f.Select(p => $"{p} {location.SystemOf(p) ?? "?"}"))));
            Diagnostics.DevLog.Note("fleet", (astray.Count == 0
                ? "everybody is where their fleet is"
                : $"not with the fleet: {string.Join(", ", astray.Select(p => $"{p} in {location.SystemOf(p)}"))}")
                + $" (fleets: {(judged.Length > 0 ? judged : "none")})");
            _lastAstray = astray;
        }

        return astray;
    }

    /// <summary>
    /// The fleets, by pilot: the profile's enabled groups with two pilots in the
    /// game or more, or, with no such group, everybody in the game as one.
    /// </summary>
    public List<IReadOnlyCollection<string>> Fleets() => Fleets(_tracker.Clients);

    private List<IReadOnlyCollection<string>> Fleets(IReadOnlyList<EveClient> clients)
    {
        var inGame = clients.Where(c => c.HasCharacter).ToList();
        var fleets = new List<IReadOnlyCollection<string>>();

        foreach (var group in _config.CharacterGroups.Where(g => g.Enabled))
        {
            var pilots = new List<string>();
            foreach (var member in group.Members)
            {
                var client = AppConfig.IsAccount(member)
                    ? GroupService.ResolveAccount(_config, clients, member)
                    : inGame.FirstOrDefault(c => c.EffectiveCharacter.Equals(member, StringComparison.OrdinalIgnoreCase));
                if (client is { HasCharacter: true }) pilots.Add(client.EffectiveCharacter);
            }
            if (pilots.Count >= 2) fleets.Add(pilots);
        }

        if (fleets.Count == 0) fleets.Add(inGame.Select(c => c.EffectiveCharacter).ToList());
        return fleets;
    }

    private string SystemLabelFor(string character, DateTime now, bool alertActive,
                                  Func<SystemLabelSettings, bool> surface)
    {
        var s = _config.SystemLabel;
        if (!s.Show || Location is null || character.Length == 0 || !surface(s)) return "";
        if (s.HideOnAlert && alertActive) return "";

        var system = Location.SystemOf(character);
        if (string.IsNullOrEmpty(system)) return "";

        if (s.When == SystemLabelWhen.AfterJump)
        {
            var at = Location.ChangedAt(character);
            if (at is null || (now - at.Value).TotalSeconds > Math.Max(1, s.Seconds)) return "";
        }

        return system;
    }

    /// <summary>
    /// What to add to a caption for a window that is not simply fine, in the
    /// language of the interface. Null when there is nothing worth saying.
    /// </summary>
    public static string? HealthNote(ClientHealth health) => health switch
    {
        // Minimised is not a fault and, with "minimise inactive clients" on, it is
        // the ordinary state of most windows - a "(minimised)" on every one would
        // flicker on the once-a-second caption and eat the width the name needs.
        // Hung and cloaked stay: those are windows something is actually wrong with.
        ClientHealth.Hung      => L.T("HealthHung"),
        ClientHealth.Cloaked   => L.T("HealthCloaked"),
        _                      => null,
    };

    /// <summary>
    /// The name line: who this is, then where, then the readings.
    ///
    /// The name is first and stays first. A notification's word used to be
    /// written in front of it, which pushed the name along the strip every time
    /// one came and went; it is now laid over the strip's right end instead
    /// (see PaintCaptionAlert), and this text does not change for it.
    /// </summary>
    private string Captioned(Tile tile, string caption, DateTime now)
    {
        var parts = new List<string> { caption };

        // The system sits right after the name - "where", before the "what" of the
        // readings. It stands down for an alert on the same line when asked.
        var system = SystemLabelFor(tile.Character, now, alertActive: tile.Effects.Any, s => s.InCaption);
        if (system.Length > 0) parts.Add(system);

        parts.AddRange(Words(ReadingsFor(tile.Character, now, Surface.Caption)));

        return string.Join(" · ", parts);
    }
}
