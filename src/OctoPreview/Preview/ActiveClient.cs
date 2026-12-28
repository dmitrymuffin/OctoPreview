using System;
using OctoPreview.Diagnostics;

namespace OctoPreview.Preview;

/// <summary>
/// Which client the ring belongs on: the one the player asked for while a
/// switch is still in flight, otherwise whatever is genuinely in front.
///
/// Clicking through clients faster than Windows can activate them is normal -
/// checking twenty ships takes a few seconds. Activations then queue up, and a
/// highlight driven by the shell alone lands on whichever one the OS has
/// reached, not the one just clicked, so it appears to skip around and arrive
/// several clients late. Following the request instead keeps it in step with
/// the hand.
///
/// But only while the hand is being obeyed. A tester with ten clients had
/// seven of them refuse to come forward for eight minutes, and because every
/// press renewed the grace, the ring walked the whole rotation over and over
/// while the screen never changed once - the tool showing its own intentions
/// back to the player as though they were facts. So a request that goes
/// unanswered twice in a row hands the ring back to reality until a switch
/// lands again.
/// </summary>
public sealed class ActiveClient
{
    /// <summary>How long the player's last request outranks what Windows reports.</summary>
    private static readonly TimeSpan IntentGrace = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How many asked-for switches in a row may go unanswered before the ring
    /// stops believing the hand. One is ordinary - the shell is often a beat
    /// behind. Two in a row is a client that is not coming.
    /// </summary>
    private const int DoubtAfter = 2;

    /// <summary>
    /// How long a request has to have waited before a newer one counts it as
    /// unanswered. 02.12, a tester holding the rotation key: a step every 35-55 ms,
    /// each landing in about 45, so every next press found the last one still
    /// on its way - two "unanswered" in a row, the ring stopped following,
    /// "a client is not switching" in the status line and a report of every
    /// window written in the middle of the roll. A request overtaken that soon
    /// says nothing either way; a client that is not coming keeps a request
    /// waiting for seconds.
    /// </summary>
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromMilliseconds(500);

    private readonly Func<IntPtr> _foreground;
    private readonly Func<IntPtr, bool> _isClient;
    private readonly Func<IntPtr, bool> _isOurs;
    private readonly Func<DateTime> _clock;

    /// <summary>The client last asked for, until it arrives or the request lapses.</summary>
    private IntPtr _intent = IntPtr.Zero;
    private DateTime _intentAt = DateTime.MinValue;

    private int _unanswered;
    private bool _doubting;

    /// <summary>
    /// The last client that was genuinely in front. Read instead of the real
    /// foreground while one of this tool's own windows has it - the settings, a
    /// dialog - so the ring does not blink off the moment the player touches the
    /// tool and back on when they return. The same rule InEve already applies to
    /// the previews' visibility: our window is not "leaving".
    /// </summary>
    private IntPtr _lastClientFront = IntPtr.Zero;

    /// <summary>
    /// Raised with true when the ring stops following requests because they
    /// stopped being answered, and with false when they are answered again.
    /// Silently drawing the truth would leave the player with a ring that
    /// suddenly ignores them and no idea why.
    /// </summary>
    public event Action<bool>? Unanswered;

    /// <param name="foreground">The window in front, as the shell reports it.</param>
    /// <param name="isClient">Whether a window is one of the game's clients.</param>
    /// <param name="isOurs">Whether a window is one of this tool's own.</param>
    public ActiveClient(Func<IntPtr> foreground, Func<IntPtr, bool> isClient, Func<IntPtr, bool> isOurs,
                        Func<DateTime>? clock = null)
    {
        _foreground = foreground;
        _isClient = isClient;
        _isOurs = isOurs;
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>
    /// The player asked to be taken to a client. Returns where the ring should
    /// go this instant: there, or - while requests are going unanswered - on
    /// whatever is actually in front.
    /// </summary>
    public IntPtr Asked(IntPtr handle)
    {
        var foreground = _foreground();

        // Did the previous request ever arrive? Asked here rather than on a
        // timer, because this is the moment we have both halves in hand.
        if (_intent != IntPtr.Zero && foreground != _intent)
        {
            if (_clock() - _intentAt >= AnswerWithin) NoteUnanswered();
        }
        else if (_intent != IntPtr.Zero) NoteAnswered();

        _intent = handle;
        _intentAt = _clock();

        return _doubting ? foreground : handle;
    }

    /// <summary>Where the ring belongs right now.</summary>
    public IntPtr Current()
    {
        var foreground = _foreground();

        // Our own window in front is not the player leaving their client. Keep
        // the ring on the client they were on; remember only real clients, so a
        // browser in between does not become "where they were".
        if (_isOurs(foreground))
        {
            if (DevLog.Enabled && _lastClientFront != IntPtr.Zero)
                DevLog.Note("tick", $"front is ours ({WindowFacts.Hex(foreground)}) - ring stays on {WindowFacts.Hex(_lastClientFront)}");
            foreground = _lastClientFront;
        }
        else if (foreground != IntPtr.Zero && _isClient(foreground))
        {
            _lastClientFront = foreground;
        }

        if (_intent == IntPtr.Zero) return foreground;

        // Arrived - stop overriding, and start believing requests again.
        if (foreground == _intent)
        {
            _intent = IntPtr.Zero;
            NoteAnswered();
            return foreground;
        }

        // While requests are going unanswered the ring shows what is actually
        // in front, however stale that looks. A ring that lies about where the
        // player is costs more than a ring that lags.
        if (!_doubting && _clock() - _intentAt < IntentGrace) return _intent;

        // The switch never happened - the window may have closed. Let reality win.
        _intent = IntPtr.Zero;
        return foreground;
    }

    private void NoteUnanswered()
    {
        if (_doubting) return;
        if (++_unanswered < DoubtAfter) return;

        _doubting = true;
        Unanswered?.Invoke(true);
    }

    private void NoteAnswered()
    {
        _unanswered = 0;
        if (!_doubting) return;

        _doubting = false;
        Unanswered?.Invoke(false);
    }
}
