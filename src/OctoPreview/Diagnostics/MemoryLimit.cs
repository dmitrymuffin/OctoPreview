using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Win32;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Notices the machine running out of memory to hand out - the commit charge,
/// not the RAM. An EVE client holds four and more gigabytes it has asked
/// Windows for, of which a quarter sits in RAM and the rest in the page file
/// and the compressed store (owner's desk, 06.12: seven clients, 7.5 GB in
/// Task Manager's column, 30 GB committed). RAM filling up only slows things;
/// the commit charge reaching its ceiling is when a client asking for more is
/// refused, and an EVE client refused memory closes.
///
/// The ceiling is what the charge can grow to, not where it stands: RAM plus
/// each page file at the largest size it is allowed (see <see cref="Ceiling"/>).
/// Windows grows a page file as the charge nears the current limit, so being
/// close to that limit is ordinary and saying so would cry wolf.
///
/// A light warning by the owner's word (06.12): a line in the status, the
/// start and end in the logs, nothing that sounds or pops up. It counts once
/// the charge has stayed at <see cref="Limit"/> of the ceiling for
/// <see cref="Hold"/>, and ends under <see cref="Back"/>.
///
/// Pure apart from <see cref="ReadPagingFiles"/>: readings come in from the
/// resource meter, so a test plays an evening out in numbers.
/// </summary>
public sealed class MemoryLimit
{
    public const double Limit = 0.90;
    public const double Back = 0.85;

    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(30);

    /// <summary>One stretch near the ceiling: since when, and the highest the charge got.</summary>
    public sealed record Episode(DateTime From, DateTime To, double PeakMb, double CeilingMb)
    {
        public TimeSpan Length => To - From;
    }

    private DateTime? _since;
    private double _peak;
    private volatile Episode? _now;

    /// <summary>The stretch going on, once it has lasted <see cref="Hold"/>; null otherwise.</summary>
    public Episode? Now => _now;

    /// <summary>
    /// One reading. Returns a line for the logs when a stretch starts or ends,
    /// null when nothing changed or the ceiling is not known.
    /// </summary>
    public string? Note(DateTime at, double commitMb, double ceilingMb)
    {
        if (ceilingMb <= 0) return null;

        var share = commitMb / ceilingMb;
        var over = _since is null ? share >= Limit : share >= Back;
        if (!over)
        {
            var ended = _now;
            _since = null;
            _peak = 0;
            _now = null;
            return ended is null
                ? null
                : $"memory is back under {Back:P0} of what can be handed out after {(at - ended.From).TotalMinutes:F0} min " +
                  $"(peak {Gb(ended.PeakMb)} of {Gb(ended.CeilingMb)} GB), now {Gb(commitMb)} GB";
        }

        _since ??= at;
        _peak = Math.Max(_peak, commitMb);

        var started = _now is null && at - _since.Value >= Hold;
        _now = at - _since.Value >= Hold ? new Episode(_since.Value, at, _peak, ceilingMb) : null;

        return started
            ? $"memory is running low: {Gb(commitMb)} of {Gb(ceilingMb)} GB committed ({share:P0}) - a client refused memory closes"
            : null;
    }

    private static string Gb(double mb) => (mb / 1024).ToString("F1", CultureInfo.InvariantCulture);

    // ---- the ceiling -----------------------------------------------------------

    /// <summary>
    /// What the commit charge can grow to, in MB: RAM plus every page file at
    /// its largest. Never below the limit Windows reports now - a page file
    /// already grown past what the registry says is still there.
    ///
    /// The registry's PagingFiles holds one entry per file:
    ///   "c:\pagefile.sys 16384 32768"  set by hand: initial and largest, MB;
    ///   "c:\pagefile.sys 0 0" or "c:\pagefile.sys"  sized by Windows on that drive;
    ///   "?:\pagefile.sys"  sized by Windows, on whichever drive it picks.
    /// A file Windows sizes may grow to three times RAM or 4 GB, whichever is
    /// more - its documented ceiling; the drive's free space can cut it short,
    /// which this does not see. No entries: no page file, and the ceiling is RAM.
    /// </summary>
    public static double Ceiling(IReadOnlyList<string> pagingFiles, double ramMb, double currentLimitMb)
    {
        double files = 0;
        foreach (var entry in pagingFiles)
        {
            var parts = entry.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;

            var largest = parts.Length >= 3 && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var max) ? max : 0;
            files += largest > 0 ? largest : Math.Max(3 * ramMb, 4096);
        }
        return Math.Max(ramMb + files, currentLimitMb);
    }

    /// <summary>The PagingFiles entries, or null when the registry could not be read.</summary>
    public static string[]? ReadPagingFiles()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
            return key?.GetValue("PagingFiles") as string[] ?? Array.Empty<string>();
        }
        catch (Exception caught)
        {
            Problems.PagingFilesUnread.ReportOnce("PagingFiles", caught);
            return null;
        }
    }
}
