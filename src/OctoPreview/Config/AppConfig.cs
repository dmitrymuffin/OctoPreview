using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OctoPreview.Config;

/// <summary>
/// Everything the tool remembers between runs: one file, config.json.
///
/// This file is what is stored. What the class does with it is beside it:
/// the rotations and the hot group's rules in AppConfig.Groups.cs, the profiles
/// in AppConfig.Profiles.cs, the default alert rules in AppConfig.Alerts.cs,
/// and reading, upgrading and writing the file in AppConfig.Storage.cs.
/// </summary>
public sealed partial class AppConfig
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public bool PilotLibraryCollapsed { get; set; }

    /// <summary>The pilot library lists accounts - each a card of its pilots' faces - instead of pilots.</summary>
    public bool PilotLibraryShowsAccounts { get; set; }
    public PreviewSettings Preview { get; set; } = new();

    public List<Profile> Profiles { get; set; } = new();

    /// <summary>Which profile is in force. Points at <see cref="Profile.Id"/>.</summary>
    public string ActiveProfileId { get; set; } = "";

    /// <summary>
    /// The profile in force. Everything a profile owns is read straight off it
    /// rather than copied into the config and back, so there is nothing to keep in
    /// step and nothing to get out of step.
    /// </summary>
    [JsonIgnore]
    public Profile Active { get; private set; } = new();

    [JsonIgnore]
    public Dictionary<string, PreviewPlacement> Placements => Active.Placements;

    [JsonIgnore]
    public Dictionary<string, PreviewPlacement> BlankPlacements => Active.BlankPlacements;

    [JsonIgnore]
    public Dictionary<string, PreviewPlacement> CompactPlacements => Active.CompactPlacements;

    [JsonIgnore]
    public List<PinnedRegion> PinnedRegions => Active.PinnedRegions;

    [JsonIgnore]
    public Dictionary<string, string> ClientFrameColours => Active.ClientFrameColours;

    [JsonIgnore]
    public Dictionary<string, string> ClientActiveColours => Active.ClientActiveColours;

    [JsonIgnore]
    public List<string> KeepMirror => Active.KeepMirror;

    // Read once from an older config, folded into the first profile, then dropped.
    // Nulls are not written, so they leave the file on the next save.
    [JsonPropertyName("Placements")]
    public Dictionary<string, PreviewPlacement>? LegacyPlacements { get; set; }

    [JsonPropertyName("PinnedRegions")]
    public List<PinnedRegion>? LegacyPinnedRegions { get; set; }

    [JsonPropertyName("ClientFrameColours")]
    public Dictionary<string, string>? LegacyClientFrameColours { get; set; }

    public List<AlertRule> Alerts { get; set; } = DefaultAlerts();

    public List<HotkeyBinding> Hotkeys { get; set; } = new()
    {
        new HotkeyBinding { Action = "NextClient",     Gesture = "Alt+Oem3" },
        new HotkeyBinding { Action = "PreviousClient", Gesture = "Alt+Shift+Oem3" },
        new HotkeyBinding { Action = "ToggleOverlays", Gesture = "Alt+F11" },
        new HotkeyBinding { Action = "ToggleCrops",    Gesture = "Alt+F10" },
        new HotkeyBinding { Action = "ToggleLock",     Gesture = "Alt+F12" },
    };

    /// <summary>
    /// Rotations over client slots - they follow the window, so swapping which
    /// character is logged into an account does not disturb them.
    /// </summary>
    public List<HotkeyGroup> ClientGroups { get; set; } = new();

    /// <summary>Rotations over named characters - they follow the pilot.</summary>
    public List<HotkeyGroup> CharacterGroups { get; set; } = new();

    /// <summary>
    /// Every character this tool has seen. Groups are usually built for an alt
    /// that is not logged in at that moment, so the list has to remember who
    /// exists rather than only who is on screen right now.
    /// </summary>
    public List<string> KnownCharacters { get; set; } = new();

    /// <summary>
    /// The build that last wrote these settings ("0.2.0-beta build 136"). A
    /// different one opening them copies the file aside first - a way back if the
    /// new build, or an old one run again, gets them wrong.
    /// </summary>
    public string? SavedBy { get; set; }

    /// <summary>
    /// Each pilot's character id, as the game's logs gave it, kept so a pilot
    /// has their face - and their account - without the logs: a folder cleared,
    /// a new computer, logs OneDrive keeps in the cloud. A public number; it goes
    /// nowhere but into the portrait's address.
    /// </summary>
    public Dictionary<string, long> CharacterIds { get; set; } = new(System.StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Who was last logged into each running client, so the binding survives the
    /// tool being restarted while the clients sit on the character screen. Keyed
    /// by process, which is the only identity a window has while nobody is flying
    /// it. The list is rebuilt from the live clients whenever it changes, so a
    /// client that has closed drops out on its own.
    /// </summary>
    public List<ClientMemory> ClientMemories { get; set; } = new();

    /// <summary>
    /// Override when the logs are not where the shell says Documents is. Any of
    /// the logs root, Gamelogs or Chatlogs is accepted; <see cref="Logs.LogFolders"/>
    /// finds the other two from it.
    /// </summary>
    public string? GameLogDirectory { get; set; }

    /// <summary>
    /// Whether the combat logs are tailed for notifications at all. A tail is
    /// a stat of every live file four times a second, which is not nothing on
    /// the machines this tool has to be gentle with, and not everyone wants to
    /// be told when an alt is shot.
    ///
    /// Off until the player turns it on (owner, 28.12, for the first release):
    /// a program that starts reading the game's logs unasked scares people.
    /// A file written before that carries its own answer and keeps it.
    /// </summary>
    public bool WatchGameLogs { get; set; }

    /// <summary>
    /// Read once from a config written before the Log tool became a report.
    /// "None" meant "do not read logs at all", which took the notifications
    /// down with it; that half survives as the notifications' own switch. The
    /// rest - how far back to read - is a question the report asks each time.
    /// </summary>
    [JsonPropertyName("LogHistory")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LogHistory? LegacyLogHistory { get; set; }

    /// <summary>What the report was last built with, so the tab opens set up the way it was left.</summary>
    public ReportSettings Report { get; set; } = new();

    /// <summary>One switch over every alert sound, for when the room has to be quiet.</summary>
    public bool AlertsMuted { get; set; }

    /// <summary>
    /// How loud the alerts are altogether, per cent. Each rule's own volume is
    /// a share of this one, so turning the tool down for a quiet evening does
    /// not lose the balance between the rules that was set once.
    /// </summary>
    public int AlertVolume { get; set; } = 100;

    /// <summary>Whether the feed is unfolded on the notifications tab. Folded by default: it is a record, not a setting.</summary>
    public bool ShowAlertFeed { get; set; }

    /// <summary>What is coming in on a pilot, per second, and where it is shown.</summary>
    public ReadingsSettings Readings { get; set; } = new();

    /// <summary>
    /// What is kept out of everyday use while CCP's word on it is not ours: the
    /// crops - a piece of one client shown over another, which their 2016
    /// statement names as against the rules. Off until the hidden way in - ten
    /// quick clicks on the author's portrait in Settings - and kept on after.
    ///
    /// Not a switch in the file: what is saved is <see cref="DeveloperKey"/>, a
    /// token only those clicks can write (see <see cref="DeveloperUnlock"/>). An
    /// old "DeveloperMode": true is read past and means nothing.
    /// </summary>
    [JsonIgnore]
    public bool DeveloperMode
    {
        get => _developerMode ??= DeveloperUnlock.Opens(DeveloperKey);
        internal set
        {
            DeveloperKey = value ? DeveloperUnlock.Issue() : null;
            _developerMode = value;
        }
    }

    private bool? _developerMode;

    /// <summary>The token behind <see cref="DeveloperMode"/>: sealed for this Windows user, unreadable and unwritable by hand.</summary>
    public string? DeveloperKey
    {
        get => _developerKey;
        set { _developerKey = value; _developerMode = null; }
    }

    private string? _developerKey;

    public SystemLabelSettings SystemLabel { get; set; } = new();

    /// <summary>
    /// UI language code: en or ru. Applied at startup. A first start takes the
    /// system's (<see cref="Localization.L.SystemCode"/>, in Load); the value
    /// here is what a file without the word means.
    /// </summary>
    public string Language { get; set; } = "en";

    /// <summary>
    /// Closing the window hides it to the tray instead of quitting. On by
    /// default (owner, 28.12, for the first release): the previews are what
    /// the program is for, and a newcomer who closes the settings window
    /// should not lose them. Quitting is in the tray menu.
    /// </summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Start with no window, just the tray icon.</summary>
    public bool StartMinimisedToTray { get; set; }

    /// <summary>
    /// Pilots' faces in the lists, from CCP's image server - the one thing the
    /// tool fetches from the network, and only a character id goes out. Off,
    /// the lists show initials and nothing is asked. See Clients/Portraits.
    /// </summary>
    public bool ShowPortraits { get; set; } = true;

    /// <summary>
    /// Killmails of the player's pilots from zKillboard, for the wall in the
    /// logs section (owner, 28.12). Off by default: on, a press of the wall's
    /// button asks zKillboard about each pilot that was in the game lately,
    /// by character id, and CCP for the names in the answer. Off, not one
    /// request is made. See Killmails/KillFeed.
    /// </summary>
    public bool Killmails { get; set; }

    /// <summary>
    /// Look for a newer build on GitHub Releases - at the start and every few
    /// hours. On by default; off, not one request is made. Only the request to
    /// GitHub goes out, with the build in its User-Agent and nothing about the
    /// player (the owner's word, docs/plan.md B). See Updates/UpdateCheck.
    /// </summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// The build the player skipped on the update screen ("0.2.0-beta.140"):
    /// that one is not asked about again, at the start or on the way out; a
    /// newer one is. Settings still offer it. Null when none was skipped.
    /// </summary>
    public string? SkippedUpdate { get; set; }

    /// <summary>The side menu as a narrow strip of icons rather than icons with names. The player's pick, kept.</summary>
    public bool MenuCollapsed { get; set; }

    /// <summary>The first-run card was put away, or one of its three ways was taken.</summary>
    public bool Welcomed { get; set; }

    /// <summary>The load on the status line as numbers rather than one word.</summary>
    public bool LoadNumbers { get; set; }

    /// <summary>
    /// Whether switching hotkeys apply everywhere, or only while EVE - or one of
    /// this tool's own windows, previews included - is in front.
    ///
    /// Limited by default, and the default matters: a low-level hook that swallows
    /// a press swallows it for the whole machine, and the side buttons already mean
    /// Back and Forward in every browser and file manager there is.
    /// </summary>
    public bool HotkeysOnlyInEve { get; set; } = true;

    /// <summary>
    /// Minimise a client while it is not the active one, to spare a weak machine
    /// the cost of rendering every window at once. Off by default - it changes how
    /// the desk behaves, and a change like that is opted into, not sprung. The
    /// clients listed in <see cref="Profile.KeepMirror"/> are exempt, so their
    /// preview keeps mirroring live; everyone else is minimised while inactive and
    /// restored the moment they are switched to.
    /// </summary>
    public bool MinimizeInactive { get; set; }

    /// <summary>
    /// Write every parsed gamelog event to a diagnostic file - why the
    /// current-system label can be told apart from a client that logs nothing.
    /// On by default: a report must not depend on somebody having turned logging
    /// on before the thing happened. The player may turn it off.
    /// </summary>
    public bool LogEvents { get; set; } = true;

    /// <summary>
    /// The everything-log: every overlay decision, every tick's choice for the
    /// active tile, every change of the front and what Windows answered. On by
    /// default, for the same reason as <see cref="LogEvents"/>. See Diagnostics.DevLog.
    /// </summary>
    public bool DevLog { get; set; } = true;

    /// <summary>
    /// Both logs were forced on, their switches locked, until build 99; a file
    /// from then says "off" for both only because nobody could say otherwise.
    /// Set once they have been turned on for it, so a later "off" is the player's.
    /// </summary>
    public bool LogsOnByDefault { get; set; }

    /// <summary>
    /// The name strip carried notification words and live figures that changed
    /// under the name every moment, and it flickered hard enough to hurt (build
    /// 116). Set once they have been taken off it for this file; the switches are
    /// the player's after that, until the strip is reworked.
    /// </summary>
    public bool NameBarQuiet { get; set; }

    /// <summary>
    /// Whether the rules still wearing the blinking defaults of before 14.12
    /// have been given today's calm ones (see CalmTheOldLooks). Once.
    /// </summary>
    public bool CalmLooks { get; set; }

    /// <summary>
    /// Draw this tool's own windows without the graphics card. Set by the tool
    /// itself after its render thread died once (see Diagnostics.RenderFailure)
    /// and kept until unticked in Diagnostics. The previews are DWM's and are
    /// not affected; only the frames, captions and settings take the slower path.
    /// </summary>
    public bool SoftwareRender { get; set; }

    /// <summary>Names and accounts the client-settings tab has learnt. See <see cref="ClientSettingsMemory"/>.</summary>
    public ClientSettingsMemory ClientSettings { get; set; } = new();

    /// <summary>
    /// Whether the tray's "close all clients" asks first. True until the player
    /// ticks "don't show again" in that dialog, which is the one place it is turned
    /// off. It stays a confirmed action for everyone who leaves the tick alone.
    /// </summary>
    public bool AskBeforeCloseClients { get; set; } = true;

    /// <summary>
    /// Whether the player has seen the fair-play note once. False on a fresh
    /// config and on every config that predates the note, so it shows once and
    /// then never again - the field is written true the moment it is dismissed.
    /// </summary>
    public bool FairPlayAccepted { get; set; }

    /// <summary>The tentacles behind the window: moving, one still frame, or none. See Controls/Kraken.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public BackdropMode Backdrop { get; set; } = BackdropMode.Live;

    /// <summary>Seconds the backdrop has moved since the last crab - kept, since an hour of the window in front rarely fits in one run.</summary>
    public double BackdropAwake { get; set; }

    /// <summary>The accent colour, the player's pick; taken up at start. See Controls/UiAccent.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AccentChoice Accent { get; set; } = AccentChoice.Copper;
}

public enum AccentChoice { Copper, DryRose, Plum, Bone }

public enum BackdropMode { Live, Still, Off }
