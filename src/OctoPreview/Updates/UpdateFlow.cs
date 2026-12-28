using System;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Diagnostics;

namespace OctoPreview.Updates;

/// <summary>The two moments the update screen is shown at - and the only two.</summary>
public enum UpdateMoment
{
    /// <summary>The program has just started.</summary>
    Launch,
    /// <summary>The player is leaving, and asked at the start to be asked then.</summary>
    Exit,
}

/// <summary>What the player picked on the update screen.</summary>
public enum UpdateChoice
{
    /// <summary>At the start: an installed copy downloads the build, puts it in and starts again; a zip copy opens the release page.</summary>
    UpdateNow,
    /// <summary>At the start: not now - show the screen again on the way out.</summary>
    AskOnClose,
    /// <summary>Either moment: never ask about this build again. A newer one is asked about.</summary>
    Skip,
    /// <summary>At the start, the screen's X: nothing remembered, nothing asked on the way out; the next start asks again.</summary>
    NotNow,
    /// <summary>On the way out: an installed copy downloads the build and puts it in without starting it; a zip copy opens the release page. Then the program closes.</summary>
    UpdateAndClose,
    /// <summary>On the way out: close as it is. The screen's X there means the same - the player was leaving.</summary>
    JustClose,
}

/// <summary>
/// When the update screen is shown, and what the player's answers leave behind.
///
/// The owner's rule: the question is asked at the start - update, ask me when I
/// close, skip this build - and on the way out if the player asked for that, and
/// never in the middle of a session. So the look made at the start (at once, not
/// on a timer) is the only one that can bring the screen up by itself; the looks
/// every quarter of an hour after it change the settings row, the status line
/// and the side menu, where an update button comes up - and a press on that
/// button is the player asking for the screen.
///
/// The start lasts two minutes. A program started with Windows is often ahead
/// of the network, and a look that got no answer then is made again, twice
/// (<see cref="Again"/>): whichever answers first is the look at the start.
/// After that the session is under way and nothing comes up by itself.
///
/// A skipped build is written into the settings and is not asked about again,
/// at the start or on the way out; a newer one is. Settings still offer the
/// skipped one, for a player who changes their mind.
///
/// Knows nothing of windows: the screen is the caller's (<c>show</c>), and so is
/// the update itself.
/// </summary>
public sealed class UpdateFlow
{
    private readonly UpdateCheck _check;
    private readonly Func<string?> _skipped;
    private readonly Action<string> _skip;
    private readonly Action<Found, UpdateMoment> _show;
    private readonly Func<TimeSpan, Task> _wait;
    private int _launched;

    /// <summary>When the look at the start is made again after no answer: 20 seconds in, and two minutes in.</summary>
    public static readonly TimeSpan[] Again = { TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(100) };

    /// <param name="check">The check, already made.</param>
    /// <param name="skipped">The build skipped earlier, as written in the settings.</param>
    /// <param name="skip">Writes a skipped build into the settings.</param>
    /// <param name="show">Brings the screen up; called on whatever thread the look finished on.</param>
    /// <param name="wait">The pause before a look is made again; a test has no two minutes.</param>
    public UpdateFlow(UpdateCheck check, Func<string?> skipped, Action<string> skip, Action<Found, UpdateMoment> show,
        Func<TimeSpan, Task>? wait = null)
    {
        _check = check;
        _skipped = skipped;
        _skip = skip;
        _show = show;
        _wait = wait ?? (pause => Task.Delay(pause));
    }

    /// <summary>The player asked, at the start, to be asked again on the way out. For this run only.</summary>
    public bool AskOnClose { get; private set; }

    /// <summary>
    /// The look at the start, made at once, and the screen when it found a build
    /// that was not skipped. Once a run: a second call does nothing. A look that
    /// got no answer is made again within the first two minutes.
    /// </summary>
    public async Task Launch()
    {
        if (Interlocked.Exchange(ref _launched, 1) == 1) return;

        await _check.CheckNow().ConfigureAwait(false);
        foreach (var pause in Again)
        {
            if (_check.State.Stage != UpdateStage.CheckFailed) break;
            DevLog.Note("update", $"no answer at the start: asking again in {pause.TotalSeconds:0} s");
            await _wait(pause).ConfigureAwait(false);
            await _check.CheckNow().ConfigureAwait(false);
        }

        var state = _check.State;
        if (Offer() is { } found)
        {
            DevLog.Note("update", $"update screen at the start: {found.Version}");
            _show(found, UpdateMoment.Launch);
        }
        else if (state.Found is { } skipped && IsSkipped(skipped))
        {
            DevLog.Note("update", $"{skipped.Version} was skipped: no screen");
        }
    }

    /// <summary>The build on offer, unless the player skipped it.</summary>
    public Found? Offer()
    {
        var state = _check.State;
        return state.Found is { } found &&
               state.Stage is UpdateStage.Available or UpdateStage.DownloadFailed or UpdateStage.ApplyFailed &&
               !IsSkipped(found)
            ? found
            : null;
    }

    /// <summary>The player skipped this very build. A newer one is not skipped.</summary>
    public bool IsSkipped(Found found) =>
        ReleaseVersion.Parse(_skipped()) is { } skipped && skipped.Equals(found.Version);

    /// <summary>The build to ask about on the way out: only when the player asked for that, and it is still on offer.</summary>
    public Found? AtExit() => AskOnClose ? Offer() : null;

    /// <summary>What the player picked, written down. The update itself is the caller's.</summary>
    public void Chose(UpdateChoice choice, Found found, UpdateMoment moment)
    {
        DevLog.Note("update", $"update screen ({moment.ToString().ToLowerInvariant()}): {choice} for {found.Version}");
        switch (choice)
        {
            case UpdateChoice.AskOnClose:
                AskOnClose = true;
                break;
            case UpdateChoice.Skip:
                AskOnClose = false;
                _skip(found.Version.ToString());
                DevLog.Note("update", $"build {found.Version} skipped: not asked about again");
                break;
            case UpdateChoice.UpdateAndClose:
            case UpdateChoice.JustClose:
                // Answered: the program is leaving, and is not to ask twice.
                AskOnClose = false;
                break;
        }
    }
}
