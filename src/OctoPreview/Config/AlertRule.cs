namespace OctoPreview.Config;

public sealed class AlertRule
{
    /// <summary>
    /// Fields this build does not know - written by a newer one - kept as they
    /// came and written back unchanged, so running an older build does not wipe
    /// them (16.11: build 116 took every account with it). See UnknownFieldsTests.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    public string Kind { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public bool Sound { get; set; } = true;
    public bool Toast { get; set; } = true;

    /// <summary>Suppress repeats of the same kind for this character within the window.</summary>
    public int CooldownMs { get; set; } = 3000;

    /// <summary>Ignore events below this amount: hit points for damage and repair, GJ for a neut.</summary>
    public int MinAmount { get; set; }

    /// <summary>
    /// Only when it comes from a capsuleer - for a neut, so the rats that sip
    /// at a dread's capacitor all evening are not an alarm. A neut is the one
    /// kind where the log says who and the rule does not already split it the
    /// way damage is split into PvP and PvE.
    /// </summary>
    public bool OnlyFromPlayers { get; set; }

    /// <summary>
    /// Only make a sound when the client this happened to is NOT the one in front.
    ///
    /// This is the difference between a notification and a nuisance. Being shot at
    /// is what farming sounds like; a chime for every volley on the window you are
    /// already looking at is noise you learn to ignore, and then the one alert that
    /// mattered - on a client you were not watching - is ignored with it.
    /// </summary>
    public bool OnlyWhenUnfocused { get; set; } = true;

    /// <summary>
    /// Do not show it at all on the client that is in front.
    ///
    /// Separate from <see cref="OnlyWhenUnfocused"/>, which was read as this one
    /// and is not: it silences the sound and lets the ring, the wash and the word
    /// through, which is right for incoming damage - the picture says how hard
    /// without making a noise about it - and wrong for anybody who wanted the
    /// window they are looking at left alone entirely. Both now exist and say
    /// which is which.
    ///
    /// Off by default: the flash on the active window is what the tool did
    /// before, and a setting is not a reason to change what somebody already has.
    /// </summary>
    public bool ShowOnlyWhenUnfocused { get; set; }

    /// <summary>
    /// "Window not shooting" only: how many seconds a window may be quiet
    /// before it counts. Null is the built-in 15 (FireWatch.Silence), and a
    /// null is not written, so the other rules' entries stay as they were.
    /// </summary>
    public int? SilenceSeconds { get; set; }

    /// <summary>
    /// "Window not shooting" only: seconds added for a window whose last shot
    /// was a missile - the log has it when it hits, so a new target means a
    /// whole flight of quiet. Null is the built-in 15 (FireWatch.MissileFlight).
    /// </summary>
    public int? MissileSeconds { get; set; }

    /// <summary>
    /// "System named in intel" only: the chat channels to listen to, by the
    /// name their log files carry. Null on every other rule, and a null is not
    /// written.
    /// </summary>
    public System.Collections.Generic.List<string>? Channels { get; set; }

    /// <summary>"System named in intel" only: the systems worth a notification, as the player typed them.</summary>
    public System.Collections.Generic.List<string>? Systems { get; set; }

    /// <summary>
    /// "System named in intel" only: whether a message that says the system is
    /// clear ("clr", "clear") is left alone. Null is the built-in yes.
    /// </summary>
    public bool? IgnoreClear { get; set; }

    /// <summary>
    /// "System named in intel" only: whether a near spelling of a listed
    /// system counts - no hyphen, O for 0, one slip (see IntelMatch). Null is
    /// the built-in yes.
    /// </summary>
    public bool? NearSpelling { get; set; }

    /// <summary>
    /// "System named in intel" only: whether a message one of the player's own
    /// pilots wrote counts. Null is the built-in no: the player knows what
    /// they typed.
    /// </summary>
    public bool? OwnPilots { get; set; }

    /// <summary>A .wav to play instead of the system sound. Empty means built-in.</summary>
    public string SoundFile { get; set; } = "";

    /// <summary>
    /// How loud this rule is, per cent, against the master below.
    ///
    /// Per rule because the rules are not equally important and a pack of
    /// twenty makes that unmissable: losing the server has to be heard over
    /// everything, a rat chewing on a mining barge does not. Turning the whole
    /// tool down to make the rats bearable turned the scram down with them.
    /// </summary>
    public int Volume { get; set; } = 100;

    /// <summary>What it does to the preview: ring, wash, word, how it moves, how long it stays.</summary>
    public AlertLook Look { get; set; } = new();
}
