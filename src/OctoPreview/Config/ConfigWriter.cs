using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace OctoPreview.Config;

/// <summary>
/// Puts the settings on disk: once per burst, whole or not at all, and never
/// on the thread that is trying to draw a window.
///
/// Three problems, one place to solve them.
///
/// The settings were written on every change, and a change is every notch of
/// a slider being dragged - a few hundred full serialisations and a few
/// hundred file writes for one gesture, on machines chosen for being cheap.
/// So a write is scheduled rather than done, and a burst collapses into one.
///
/// The write was <c>File.WriteAllText</c>, which truncates the file and then
/// fills it. Anything going wrong in between - the machine losing power, the
/// process being killed - leaves an empty or half-written config where an
/// evening of arranging previews used to be. So the bytes go to a temporary
/// file first and are moved over the real one, which the file system does in
/// one step or not at all.
///
/// And the open can simply fail: another copy of the tool, an antivirus, a
/// backup agent, OneDrive. One of those held the file during testing and the
/// save was lost with nothing but a line in errors.log. They all let go within
/// a moment, so a few retries turn a lost save into a slightly later one.
///
/// The text is handed in already serialised, on the caller's thread. That is
/// the whole reason this is safe: the settings are edited on the UI thread,
/// and a background thread walking those same lists to serialise them would
/// be a "collection was modified" crash waiting for a slider.
///
/// And a write never overtakes a newer one. The deferred write runs on a pool
/// thread while a flush runs on the UI thread, and a retry can hold either up
/// for most of a second; two writers of one file with no order between them
/// would let an older snapshot land after a newer one - after a reset, after
/// the last change of a session. Every ask gets a number, the disk is written
/// by one thread at a time, and a snapshot older than what is already on disk
/// is dropped.
/// </summary>
internal static class ConfigWriter
{
    /// <summary>
    /// Long enough that dragging a slider is one write, short enough that
    /// nobody can close the tool in the gap on purpose.
    /// </summary>
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(400);

    private static readonly object Gate = new();
    private static Timer? _timer;

    private static string? _path;
    private static string? _pending;

    /// <summary>The number of the ask waiting in <see cref="_pending"/>.</summary>
    private static long _pendingSerial;

    /// <summary>Every ask, counted, so two snapshots of one file can be told apart by age.</summary>
    private static long _serial;

    /// <summary>One writer at a time on the disk.</summary>
    private static readonly object Disk = new();

    /// <summary>The newest ask each file has on disk. Read and written under <see cref="Disk"/>.</summary>
    private static readonly Dictionary<string, long> Written = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What each file held after the last write, to say what the next one changes.</summary>
    private static readonly Dictionary<string, string> LastJson = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Set once settings from another computer are in place: nothing this process holds may be written over them.</summary>
    private static volatile bool _closed;

    /// <summary>
    /// Drops what is waiting and refuses every later write, for the rest of
    /// this process. Settings taken from a file are written straight to the
    /// disk and the program starts again; the old ones still in memory - and
    /// the save on the way out - must not land on top of them.
    /// </summary>
    public static void Close()
    {
        _closed = true;
        lock (Gate)
        {
            _pending = null;
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }

        // A write the timer had already begun is waited out here; it re-reads
        // the flag under the same lock, so none begins after this line. Without
        // the wait a snapshot of the old settings could land on the file a
        // moment after the new ones were moved into place.
        lock (Disk) { }
        Diagnostics.DevLog.Note("config", "writes closed for this process - new settings are on disk");
    }

    /// <summary>Writes again, after taking settings in failed and the old ones stay.</summary>
    public static void Reopen() => _closed = false;

    /// <summary>
    /// Asks for this text to be on disk shortly. A later ask about the same
    /// file replaces an earlier one - that is the coalescing. A later ask about
    /// a different file does not: the one already waiting is written first,
    /// because dropping it would be losing somebody's settings to save a write.
    /// </summary>
    public static void Queue(string path, string json)
    {
        if (_closed) return;
        string? otherPath = null, otherJson = null;
        long otherSerial = 0;

        lock (Gate)
        {
            if (_pending is not null && _path is not null &&
                !string.Equals(_path, path, StringComparison.OrdinalIgnoreCase))
            {
                otherPath = _path;
                otherJson = _pending;
                otherSerial = _pendingSerial;
            }

            _path = path;
            _pending = json;
            _pendingSerial = ++_serial;

            _timer ??= new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
            _timer.Change(Delay, Timeout.InfiniteTimeSpan);
        }

        if (otherPath is not null) Attempt(otherPath, otherJson!, otherSerial);
    }

    /// <summary>
    /// Writes whatever is waiting, now. Called when the tool is closing, where
    /// waiting four hundred milliseconds would mean losing the last change.
    /// </summary>
    public static void Flush()
    {
        string path, json;
        long serial;

        lock (Gate)
        {
            if (_pending is null || _path is null) return;

            path = _path;
            json = _pending;
            serial = _pendingSerial;
            _pending = null;
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }

        Attempt(path, json, serial);
    }

    private static void Attempt(string path, string json, long serial)
    {
        if (_closed) return;
        try { Write(path, json, serial); }
        catch (Exception ex) { Diagnostics.Problems.ConfigNotSaved.ReportOnce(path + " " + ex.GetType().Name, ex); }
    }

    /// <summary>
    /// Whole or not at all, in order, and patient about a file somebody else is
    /// holding. A snapshot older than the one on disk is not written: the ask
    /// it came from was overtaken while it waited.
    /// </summary>
    internal static void Write(string path, string json, long serial)
    {
        lock (Disk)
        {
            if (_closed) return;
            if (Written.TryGetValue(path, out var newest) && newest >= serial) return;

            var clock = System.Diagnostics.Stopwatch.StartNew();
            WriteNow(path, json);
            Written[path] = serial;
            KeepSignedCopy(path, json);

            if (Diagnostics.DevLog.Enabled)
            {
                LastJson.TryGetValue(path, out var before);
                var (lines, total) = ConfigDiff.Between(before, json);

                Diagnostics.DevLog.Note("config", $"saved {Path.GetFileName(path)}: {json.Length} chars, serial {serial}, {clock.ElapsedMilliseconds} ms, " +
                                                  (before is null ? "first write this session" : $"{total} change(s)"));
                if (before is not null)
                {
                    foreach (var line in lines) Diagnostics.DevLog.Note("config", "  " + line);
                    if (total > lines.Count) Diagnostics.DevLog.Note("config", $"  ... and {total - lines.Count} more");
                }
            }
            LastJson[path] = json;
        }
    }

    /// <summary>
    /// The file as it is on disk at the start of a session, so the first save
    /// has something to be compared with. Called once, by whoever loaded it.
    /// </summary>
    internal static void Loaded(string path, string json)
    {
        lock (Disk) LastJson.TryAdd(path, json);
    }

    /// <summary>
    /// The same settings again, in config.signed.json: what a build from before
    /// the signed settings cannot touch and the next build can put back from.
    /// See <see cref="ConfigRepair"/>. A copy that cannot be written costs the
    /// rescue, not the save.
    /// </summary>
    private static void KeepSignedCopy(string path, string json)
    {
        try { WriteNow(ConfigRepair.SignedCopyOf(path), json); }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
        }
    }

    /// <summary>
    /// The text in a file, down to the disk before the rename that follows.
    /// Renamed first, a power cut can leave the new name on a file whose
    /// contents never arrived: the right length, all zeroes.
    /// </summary>
    private static void WriteThrough(string file, string text)
    {
        using var stream = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(new UTF8Encoding(false).GetBytes(text));
        stream.Flush(flushToDisk: true);
    }

    private static void WriteNow(string path, string json)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var staging = path + ".tmp";

        // Four tries over about a second. Whatever is holding the file - a
        // scanner reading it, a sync agent uploading it - is done well inside
        // that, and a failure after it is worth hearing about.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                WriteThrough(staging, json);

                // Move rather than copy: on one volume this is a rename, and a
                // reader either sees all of the old file or all of the new one.
                File.Move(staging, path, overwrite: true);
                return;
            }
            catch (IOException caught) when (attempt < 3)
            {
                Diagnostics.ExceptionWatch.Caught(caught);
                Thread.Sleep(120 * (attempt + 1));
            }
            catch (UnauthorizedAccessException caught) when (attempt < 3)
            {
                Diagnostics.ExceptionWatch.Caught(caught);
                Thread.Sleep(120 * (attempt + 1));
            }
        }
    }
}
