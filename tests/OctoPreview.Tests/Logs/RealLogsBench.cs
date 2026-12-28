using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OctoPreview.Controls;
using OctoPreview.Logs;
using OctoPreview.Logs.Report;
using OctoPreview.Logs.Sessions;
using Xunit;
using Xunit.Abstractions;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// Not a test: a stopwatch over a real log folder, for whoever changes how the
/// reports section reads. OCTOPREVIEW_BENCH_LOGS is the folder that holds
/// Gamelogs and Chatlogs; without it this does nothing. Nothing is written to
/// that folder; the cache goes to a temporary one and is removed.
/// </summary>
public sealed class RealLogsBench
{
    private readonly ITestOutputHelper _out;
    public RealLogsBench(ITestOutputHelper output) => _out = output;

    [Fact]
    public void TheSectionsMonthWithAndWithoutTheCache()
    {
        var root = Environment.GetEnvironmentVariable("OCTOPREVIEW_BENCH_LOGS");
        if (string.IsNullOrEmpty(root)) return;
        var folders = LogFolders.Resolve(root);
        var now = DateTime.UtcNow;
        using var temp = new TempFolder("octo-bench-cache");
        var cache = new LogCache(temp.Path, "bench");

        foreach (var (days, kept) in new[] { (30, (LogCache?)null), (30, cache), (30, cache), (60, cache), (60, cache), (30, cache) })
        {
            var request = LogsPanel.SectionRequest(now, days);
            GC.Collect();
            var before = GC.GetTotalMemory(true);
            var clock = Stopwatch.StartNew();
            var report = new ReportBuilder(folders, kept).Build(request);
            var read = clock.Elapsed;
            var pve = SessionFinder.Pve(report.Index, Array.Empty<LogJoin>());
            var pvp = SessionFinder.Pvp(report.Index, Array.Empty<LogJoin>());
            var cut = clock.Elapsed - read;
            var held = GC.GetTotalMemory(true) - before;
            var size = cache.Size();
            _out.WriteLine($"{days} d {(kept is null ? "no cache" : "cache   ")}: {report.FilesRead} files, {report.FilesRead - report.FilesFromCache} opened, " +
                           $"{report.Count} lines{(report.Truncated ? " CAP" : "")}, read {read.TotalSeconds:0.00} s, cut {cut.TotalSeconds:0.00} s, held {held / 1024 / 1024} MB, " +
                           $"{pve.Count} pve, {pvp.Count} pvp, last {report.Index.Last:dd.MM HH:mm}; cache {size.Files} days {size.Bytes / 1024 / 1024} MB");
            GC.KeepAlive(report);
        }

        // And that the cache loses nothing: every line of the month, as words, both ways.
        var plain = Digest(new ReportBuilder(folders).Build(LogsPanel.SectionRequest(now, 30)).Index);
        var kept2 = Digest(new ReportBuilder(folders, cache).Build(LogsPanel.SectionRequest(now, 30)).Index);
        _out.WriteLine($"same lines with and without the cache: {plain == kept2} ({plain})");
        Assert.Equal(plain, kept2);
    }

    private static string Digest(OctoPreview.Logs.Index.LogIndex index)
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var line = new System.Text.StringBuilder();
        for (var i = 0; i < index.Count; i++)
        {
            var r = index.Records[i];
            line.Clear();
            line.Append(r.Ticks).Append('|').Append((int)r.Kind).Append('|').Append(r.Amount).Append('|').Append(index.NameOf(r.CharacterId)).Append('|')
                .Append(index.NameOf(r.ActorId)).Append('|').Append(index.NameOf(r.SubjectId)).Append('|').Append(index.NameOf(r.ChannelId)).Append('|')
                .Append(index.NameOf(r.QualityId)).Append('|').Append(index.NameOf(r.SystemId)).Append('\n');
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes(line.ToString()));
        }
        return index.Count + " lines " + Convert.ToHexString(sha.GetHashAndReset())[..16];
    }
}
