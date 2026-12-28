using System;

namespace OctoPreview.Config;

/// <summary>
/// The way into developer mode: ten quick clicks on the author's portrait.
/// Each click must come within <see cref="Gap"/> of the one before, or the
/// count starts again - so a slow, curious click or two never gets there.
/// </summary>
public sealed class DeveloperTaps
{
    public const int Needed = 10;
    public static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(700);

    private int _count;
    private DateTime _last;

    /// <summary>One click. True on the click that makes ten in a row.</summary>
    public bool Tap(DateTime now)
    {
        _count = _count > 0 && now - _last <= Gap ? _count + 1 : 1;
        _last = now;
        if (_count < Needed) return false;
        _count = 0;
        return true;
    }
}
