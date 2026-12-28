using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OctoPreview.Updates;

namespace OctoPreview.Tests.Updates;

/// <summary>A feed that answers as told and writes down what was done with it. No network.</summary>
internal sealed class FakeFeed : IReleaseFeed
{
    public bool CanInstall { get; init; } = true;
    public Found? Answer { get; set; }
    public Exception? Fail { get; set; }
    public Exception? DownloadFails { get; init; }
    public Exception? ApplyFails { get; init; }
    /// <summary>The download never ends by itself: it waits to be stopped, as a stalled connection does.</summary>
    public bool DownloadStalls { get; init; }
    /// <summary>The first looks get no answer; the ones after them do.</summary>
    public int FailFirst { get; set; }
    public int Asked;
    public List<string> Done { get; } = new();

    public Task<Found?> Newer(ReleaseVersion current, CancellationToken cancel)
    {
        var asked = Interlocked.Increment(ref Asked);
        if (Fail is not null) throw Fail;
        if (asked <= FailFirst) throw new System.Net.Http.HttpRequestException("no network yet");
        return Task.FromResult(Answer);
    }

    public async Task Download(Found found, Action<int> progress, CancellationToken cancel)
    {
        Done.Add("download " + found.Version);
        progress(50);
        if (DownloadStalls) await Task.Delay(Timeout.Infinite, cancel);
        progress(100);
        if (DownloadFails is not null) throw DownloadFails;
    }

    public void ApplyOnExit(Found found, bool restart)
    {
        if (ApplyFails is not null) throw ApplyFails;
        Done.Add((restart ? "apply " : "apply, no restart ") + found.Version);
    }
}
