namespace OctoPreview.Preview;

/// <summary>Why the previews are not on the screen, when it is the tool's doing.</summary>
public enum PreviewsAway
{
    /// <summary>They are up, or there are no clients to show.</summary>
    None,

    /// <summary>A safe start: nothing is opened until the tool is started again.</summary>
    SafeStart,

    /// <summary>Put away by the player: the button, or its key.</summary>
    PutAway,

    /// <summary>"Hide previews when EVE is not in focus", and another window is in front.</summary>
    EveNotInFront,
}
