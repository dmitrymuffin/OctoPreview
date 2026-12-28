using System;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// The worst failure this tool has is the one that does not look like a
/// failure: the client's logging checkboxes are off, the game writes nothing,
/// and the tool sits there green and silent for ever. Every alert comes from
/// those files.
///
/// The test cannot be "no lines lately" - that is what peace and quiet looks
/// like - so it is "this pilot has no log newer than the client they are
/// sitting in". The cases below are the ones that could turn that into a
/// warning on somebody who is perfectly fine.
/// </summary>
public sealed class LogSilenceTests
{
    private static readonly DateTime Now = new(2026, 9, 17, 20, 0, 0, DateTimeKind.Local);

    [Fact]
    public void APilotWithNoLogAtAllIsSilent()
    {
        var started = Now.AddMinutes(-10);
        Assert.True(LogSilence.IsSilent(started, openedAt: null, Now));
    }

    [Fact]
    public void ALogOlderThanTheClientItIsForIsSilent()
    {
        // Yesterday's file, this morning's client: the pilot logged in and
        // nothing was written for that session.
        var started = Now.AddMinutes(-30);
        Assert.True(LogSilence.IsSilent(started, started.ToUniversalTime().AddHours(-6), Now));
    }

    [Fact]
    public void ALogFromThisSessionIsNotSilent()
    {
        var started = Now.AddMinutes(-30);
        Assert.False(LogSilence.IsSilent(started, started.ToUniversalTime().AddMinutes(2), Now));
    }

    [Fact]
    public void AClientThatJustStartedIsGivenAMinute()
    {
        // The window carries a name a moment before the file exists; warning on
        // that would flash on every login.
        var started = Now.AddSeconds(-20);
        Assert.False(LogSilence.IsSilent(started, openedAt: null, Now));
    }

    [Fact]
    public void AClientOlderThanTheScanIsLeftAlone()
    {
        // Left logged in since the weekend: its log is older than the two days
        // the folder scan covers, so there is nothing to compare and nothing to
        // claim. "Older than I can see" is not "never written".
        var started = Now.AddDays(-4);
        Assert.False(LogSilence.IsSilent(started, openedAt: null, Now));
    }

    [Fact]
    public void AClientWhoseStartTimeIsUnknownIsLeftAlone()
    {
        // The enumerator could not open the process. Nothing follows from a
        // comparison against MaxValue.
        Assert.False(LogSilence.IsSilent(DateTime.MaxValue, openedAt: null, Now));
    }
}
