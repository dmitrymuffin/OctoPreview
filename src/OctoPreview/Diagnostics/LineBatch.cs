using System;
using System.Collections.Concurrent;
using System.Text;
using System.Threading;

namespace OctoPreview.Diagnostics;

/// <summary>
/// Lines on their way to one log file, written in batches.
///
/// A line used to be one trip to the disk: the folder made sure of, the file's
/// size asked for, the file opened, appended to and closed - for every line.
/// Fine at a line a second; at a fight's hundred a second it was a hundred
/// opens and closes on the log thread, and the moment a scanner held the file
/// it was a hundred waits. Now the caller only puts the line in a queue, and the
/// log thread takes everything that has gathered and writes it in one go.
///
/// The caller's share is a queue push and, for the first line of a batch, a
/// wake of the log thread. Nothing here ever blocks the window's thread.
/// </summary>
internal sealed class LineBatch
{
    /// <summary>Lines held at most while the disk is not keeping up; past it they are counted, not kept.</summary>
    private const int Cap = 50_000;

    private readonly ConcurrentQueue<string> _lines = new();
    private readonly Action<string> _write;
    private int _scheduled;
    private int _count;
    private int _dropped;

    /// <param name="write">Writes a block of whole lines to the file. Called on the log thread only.</param>
    public LineBatch(Action<string> write) => _write = write;

    public void Add(string line)
    {
        if (Volatile.Read(ref _count) >= Cap)
        {
            Interlocked.Increment(ref _dropped);
            return;
        }

        _lines.Enqueue(line);
        Interlocked.Increment(ref _count);

        // One drain in the log thread's queue at a time: the lines that arrive
        // while it waits ride along with it.
        if (Interlocked.Exchange(ref _scheduled, 1) == 0) LogQueue.Post(Drain);
    }

    private void Drain()
    {
        // Cleared before the lines are taken, so a line added while this runs
        // either is taken here or schedules the next drain - never neither.
        Volatile.Write(ref _scheduled, 0);

        var block = new StringBuilder();
        while (_lines.TryDequeue(out var line))
        {
            Interlocked.Decrement(ref _count);
            block.Append(line).Append(Environment.NewLine);
        }

        var dropped = Interlocked.Exchange(ref _dropped, 0);
        if (dropped > 0)
            block.Append($"{DateTime.Now:HH:mm:ss.fff}  log     {dropped} line(s) dropped - the disk was not keeping up").Append(Environment.NewLine);

        if (block.Length > 0) _write(block.ToString());
    }
}
