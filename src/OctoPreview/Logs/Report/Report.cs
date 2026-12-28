using System;
using OctoPreview.Logs.Index;

namespace OctoPreview.Logs.Report;

/// <summary>
/// A report: the lines that answered one request, and what it cost to get
/// them. Built once, shown until the next one replaces it, then gone.
/// </summary>
public sealed class Report
{
    public required ReportRequest Request { get; init; }

    /// <summary>The lines, in the shape the search and the table already speak.</summary>
    public required LogIndex Index { get; init; }

    public int FilesRead { get; init; }

    /// <summary>Of those, how many were not opened: their lines came from the cache.</summary>
    public int FilesFromCache { get; init; }
    public TimeSpan Elapsed { get; init; }
    public DateTime BuiltAt { get; init; }

    /// <summary>The reader stopped at the cap. What is here is the oldest part of the period.</summary>
    public bool Truncated { get; init; }

    /// <summary>The reader was told to stop. What is here is whatever it had.</summary>
    public bool Cancelled { get; init; }

    public int Count => Index.Count;

    /// <summary>The empty report a tab shows before anything was asked for.</summary>
    public static Report None { get; } = new()
    {
        Request = new ReportRequest(DateTime.MinValue, DateTime.MinValue, null, ReportKinds.None, false),
        Index = new LogIndex(),
    };
}
