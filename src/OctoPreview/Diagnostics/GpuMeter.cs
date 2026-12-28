using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace OctoPreview.Diagnostics;

/// <summary>
/// How busy the graphics card is, per process, the way Task Manager's "GPU"
/// column counts it: the busiest engine type of that process - 3D, copy,
/// video - as a share of that engine.
///
/// Read from Windows' own "GPU Engine" counters, one query for every process
/// at once, on the meter's thread. For the previews this is the number that
/// matters most: a mirror costs the compositor GPU time, not processor time.
/// Like the rest of the meter, metadata the system keeps anyway; nothing of
/// any process is read.
/// </summary>
public sealed class GpuMeter : IDisposable
{
    private const uint FormatDouble = 0x00000200;
    private const int MoreData = unchecked((int)0x800007D2);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);

    [DllImport("pdh.dll")]
    private static extern int PdhCloseQuery(IntPtr query);

    private IntPtr _query, _counter;
    private bool _failed;

    /// <summary>The last reading by process and engine type, for a figure over a group of processes.</summary>
    private Dictionary<(int Pid, string Type), double> _last = new();

    /// <summary>
    /// How busy the card is as a whole: every process summed per card and
    /// engine type, then the busiest. A machine with a card in the processor
    /// as well counts each on its own, so the idle one does not dilute it.
    /// </summary>
    public double Card { get; private set; }

    /// <summary>
    /// The busiest engine for a set of processes taken together - every EVE
    /// client - as Task Manager would add them: summed per engine type, then
    /// the busiest type. Zero when nothing of theirs used the card.
    /// </summary>
    public double ShareOf(Func<int, bool> which)
    {
        var byType = new Dictionary<string, double>();
        foreach (var ((pid, type), value) in _last)
            if (which(pid)) byType[type] = byType.TryGetValue(type, out var sum) ? sum + value : value;

        var best = 0.0;
        foreach (var value in byType.Values) best = Math.Max(best, value);
        return Math.Min(100, best);
    }

    /// <summary>Why there are no readings, when there are none: no counters on this machine, or they refused.</summary>
    public string? Unavailable { get; private set; }

    /// <summary>
    /// The share of the busiest engine, per process id, since the last call.
    /// Empty the first time - a rate needs two readings - and whenever the
    /// counters are not there.
    /// </summary>
    public Dictionary<int, double> Sample()
    {
        var result = new Dictionary<int, double>();
        _last = new();
        Card = 0;
        if (_failed) return result;

        if (_query == IntPtr.Zero)
        {
            var open = PdhOpenQueryW(null, IntPtr.Zero, out _query);
            var add = open == 0 ? PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _counter) : open;
            if (add != 0)
            {
                Fail($"the GPU counters could not be opened [{ErrorCodes.Of(add)}]");
                return result;
            }
            PdhCollectQueryData(_query);
            return result;
        }

        var collected = PdhCollectQueryData(_query);
        if (collected != 0) return result;

        uint size = 0;
        var status = PdhGetFormattedCounterArrayW(_counter, FormatDouble, ref size, out _, IntPtr.Zero);
        if (status != MoreData || size == 0) return result;

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            status = PdhGetFormattedCounterArrayW(_counter, FormatDouble, ref size, out var count, buffer);
            if (status != 0) return result;

            // pid_1234_luid_0x..._phys_0_eng_3_engtype_3D: summed per process
            // and engine type, then the busiest type is the process's figure.
            var byType = new Dictionary<(int Pid, string Type), double>();
            var byCard = new Dictionary<(string Card, string Type), double>();
            const int ItemSize = 24;   // name pointer, then status and a double
            for (var i = 0; i < count; i++)
            {
                var item = buffer + i * ItemSize;
                var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                var valueStatus = (uint)Marshal.ReadInt32(item, 8);
                if (valueStatus > 1) continue;      // not valid data

                var value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                if (value <= 0 || !TryParse(name, out var pid, out var type)) continue;

                byType[(pid, type)] = byType.TryGetValue((pid, type), out var sum) ? sum + value : value;
                var card = (CardOf(name), type);
                byCard[card] = byCard.TryGetValue(card, out var all) ? all + value : value;
            }

            _last = byType;
            foreach (var value in byCard.Values) Card = Math.Max(Card, Math.Min(100, value));
            foreach (var ((pid, _), value) in byType)
                result[pid] = Math.Min(100, Math.Max(result.TryGetValue(pid, out var best) ? best : 0, value));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return result;
    }

    /// <summary>The process and the engine type out of an instance name, or false for one that is not shaped like that.</summary>
    internal static bool TryParse(string instance, out int pid, out string type)
    {
        pid = 0;
        type = "";
        if (!instance.StartsWith("pid_", StringComparison.Ordinal)) return false;

        var end = instance.IndexOf('_', 4);
        if (end < 0 || !int.TryParse(instance.AsSpan(4, end - 4), out pid)) return false;

        var at = instance.LastIndexOf("engtype_", StringComparison.Ordinal);
        type = at < 0 ? "" : instance[(at + 8)..];
        return true;
    }

    /// <summary>The card an instance belongs to: its luid, or "" for one that names none.</summary>
    internal static string CardOf(string instance)
    {
        var at = instance.IndexOf("luid_", StringComparison.Ordinal);
        if (at < 0) return "";
        var end = instance.IndexOf("_phys", at, StringComparison.Ordinal);
        return end < 0 ? instance[at..] : instance[at..end];
    }

    private void Fail(string why)
    {
        _failed = true;
        Unavailable = why;
        DevLog.Note("meter", why + " - GPU left out of the readings");
        Dispose();
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = IntPtr.Zero;
        _counter = IntPtr.Zero;
    }
}
