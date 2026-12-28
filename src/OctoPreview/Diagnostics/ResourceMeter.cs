using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OctoPreview.Interop;

namespace OctoPreview.Diagnostics;

/// <summary>
/// What this process, the compositor and the EVE clients are costing the
/// machine, sampled every couple of seconds for the status line, and written
/// down every ten for a log a tester can attach to "it felt heavy".
///
/// One snapshot of the kernel's process list per sample (see ProcessSnapshot):
/// the numbers Task Manager shows, for processes this tool could not open -
/// a client started as administrator, and dwm.exe, which draws the previews.
/// Metadata only; nothing here reads a byte of any process or sends it anything.
///
/// Its own thread, below normal priority: the point of the meter is to notice
/// when the tool is in the game's way, so it must not be.
///
/// The log also has a line for every client under each reading: who it is,
/// its share of the processor and how many cores' worth that is, its memory,
/// its share of the graphics card, and whether it is minimised or in front.
/// The sum of all clients could not say which one of them was choking - a
/// client that drew two frames a second in a fight while the totals looked
/// calm (2026-11-01) - and EVE draws on one thread, so "1.0 cores" on one
/// client is the figure that says it was at its limit.
/// </summary>
public sealed class ResourceMeter : IDisposable
{
    /// <summary>
    /// One reading. CPU is percent of the whole machine, as Task Manager counts
    /// it. Memory is the private working set - Task Manager's "Memory" column -
    /// with the commit charge (what this used to show) kept beside it for the log.
    /// </summary>
    public sealed record Sample(
        DateTime At,
        double OwnCpu, double OwnMemoryMb, double OwnCommitMb, double HeapMb, int Gen2,
        double DwmCpu, double DwmMemoryMb,
        int Clients, double EveCpu, double EveMemoryMb, double EveWorkingSetMb, int Minimised,
        double OwnGpu = 0, double DwmGpu = 0, double EveGpu = 0, bool GpuKnown = false,
        IReadOnlyList<ClientSample>? PerClient = null, double CardGpu = 0,
        double EveCommitMb = 0, double RamUsedMb = 0, double CommitMb = 0, double CommitLimitMb = 0, double CommitCeilingMb = 0);

    /// <summary>One client in a reading: CPU as percent of the whole machine and as cores' worth, the private working set, the busiest engine of the card.</summary>
    /// <remarks>
    /// <c>CommitMb</c> is what the client has asked Windows for - Task Manager's
    /// "Commit size". Measured on the owner's desk (06.12) it was four times
    /// the memory column: 4.2-4.5 GB a client against 0.7-1.5 GB, the rest in
    /// the page file and the compressed store. The memory column alone made
    /// seven clients look like 7.5 GB when they held 30.
    /// </remarks>
    public sealed record ClientSample(string Name, int Pid, double Cpu, double Cores, double MemoryMb, double Gpu, bool Minimised, bool Front,
                                      double CommitMb = 0);

    /// <summary>A client as the host knows it: its process, its window and who is in it.</summary>
    public readonly record struct Watched(int Pid, IntPtr Window, string Name);

    public enum Health { Fine, Warm, Hot }

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>With no client running a reading every two seconds measures nothing worth it: one every ten, each logged.</summary>
    private static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(10);

    /// <summary>No client is running. Set by the host.</summary>
    public bool Idle { get => Volatile.Read(ref _idle); set => Volatile.Write(ref _idle, value); }
    private bool _idle;
    private const int LogEvery = 5;

    /// <summary>
    /// Where "more than it should" starts, for this tool alone. Steady state on
    /// a twelve-client desk is well under one percent of the machine and about
    /// seventy megabytes of Task Manager's memory; the first index build runs
    /// hotter than this for a minute and is allowed to.
    /// </summary>
    private const double WarmCpu = 3, HotCpu = 10;
    private const double WarmMb = 400, HotMb = 1000;

    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<int, long> _before = new();
    private readonly GpuMeter _gpu = new();
    private readonly GpuLimit _limit = new();
    private readonly MemoryLimit _memory = new();
    private readonly FrontStall _stall = new();

    /// <summary>The page file entries from the registry, read once: changing them takes a restart of Windows anyway. Null when unreadable.</summary>
    private readonly string[]? _pagingFiles = MemoryLimit.ReadPagingFiles();
    private Thread? _thread;
    private Sample? _current;
    private int _tick;

    /// <summary>The clients - process, window, pilot - for the per-client lines and how many are minimised. Set by the host; read on the meter's thread.</summary>
    public Func<IReadOnlyList<Watched>>? Clients { get; set; }

    public static string LogPath => Path.Combine(Storage.Folder, "resources.log");

    /// <summary>The latest reading, or null before the first one lands.</summary>
    public Sample? Current => Volatile.Read(ref _current);

    /// <summary>The graphics card at its limit right now, or null.</summary>
    public GpuLimit.Episode? LimitNow => _limit.Now;

    /// <summary>The last time the card was at its limit, or null.</summary>
    public GpuLimit.Episode? LimitLast => _limit.Last;

    /// <summary>Memory close to all Windows can hand out, right now, or null.</summary>
    public MemoryLimit.Episode? MemoryLowNow => _memory.Now;

    public static Health Judge(Sample s) =>
        s.OwnCpu >= HotCpu || s.OwnMemoryMb >= HotMb ? Health.Hot
        : s.OwnCpu >= WarmCpu || s.OwnMemoryMb >= WarmMb ? Health.Warm
        : Health.Fine;

    public void Start()
    {
        if (_thread is not null) return;

        OpenLog();

        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "OctoPreview resource meter",
            Priority = ThreadPriority.BelowNormal,
        };
        _thread.Start();
    }

    private void Loop()
    {
        var ct = _stop.Token;
        var self = Environment.ProcessId;
        var session = System.Diagnostics.Process.GetCurrentProcess().SessionId;

        Measure(self, session, DateTime.UtcNow, DateTime.UtcNow, prime: true);

        try { Run(ct, self, session); }
        finally { _gpu.Dispose(); }
    }

    private void Run(CancellationToken ct, int self, int session)
    {
        var at = DateTime.UtcNow;
        while (!ct.WaitHandle.WaitOne(Idle ? IdleInterval : Interval))
        {
            try
            {
                var now = DateTime.UtcNow;
                var sample = Measure(self, session, at, now, prime: false);
                at = now;
                if (sample is null) continue;

                Volatile.Write(ref _current, sample);
                if (++_tick % LogEvery == 0 || Idle) Log(sample);
                WatchLimit(sample);
                WatchMemory(sample);
                WatchFront(sample);
            }
            catch (Exception caught)
            {
                ExceptionWatch.Caught(caught);
                // The next tick is two seconds away.
            }
        }
    }

    /// <summary>
    /// One reading from one snapshot. Processor time is a running total per
    /// process, so each is remembered by id and the difference taken; a process
    /// seen for the first time contributes nothing until the next sample.
    /// </summary>
    private Sample? Measure(int self, int session, DateTime from, DateTime now, bool prime)
    {
        var list = ProcessSnapshot.Take();
        if (list.Count == 0) return null;
        _gpu.Sample();

        // Ticks are 100 ns; the whole machine's worth of them in the interval.
        var wall = (now - from).TotalMilliseconds * 10_000 * Environment.ProcessorCount;

        double own = 0, dwm = 0, eve = 0;
        long ownMem = 0, ownCommit = 0, dwmMem = 0, eveMem = 0, eveWs = 0, eveCommit = 0;
        var clients = 0;
        var seen = new HashSet<int>();
        var evePids = new HashSet<int>();
        var dwmPids = new HashSet<int>();
        var perEve = new Dictionary<int, (double Cpu, long Memory, long Commit)>();

        foreach (var p in list)
        {
            var isSelf = p.Pid == self;
            var isEve = p.Name.Equals("exefile.exe", StringComparison.OrdinalIgnoreCase);
            var isDwm = p.Session == session && p.Name.Equals("dwm.exe", StringComparison.OrdinalIgnoreCase);
            if (!isSelf && !isEve && !isDwm) continue;

            seen.Add(p.Pid);
            var used = _before.TryGetValue(p.Pid, out var was) ? Math.Max(0, p.CpuTicks - was) : 0;
            _before[p.Pid] = p.CpuTicks;

            if (isSelf) { own = used; ownMem = p.PrivateWorkingSet; ownCommit = p.Commit; }
            else if (isDwm) { dwm += used; dwmMem += p.PrivateWorkingSet; dwmPids.Add(p.Pid); }
            else
            {
                eve += used; eveMem += p.PrivateWorkingSet; eveWs += p.WorkingSet; eveCommit += p.Commit; clients++; evePids.Add(p.Pid);
                perEve[p.Pid] = (used, p.PrivateWorkingSet, p.Commit);
            }
        }

        foreach (var id in new List<int>(_before.Keys))
            if (!seen.Contains(id)) _before.Remove(id);

        if (prime || wall <= 0) return null;

        var machine = Machine();
        var watched = Watching();
        var minimised = 0;
        foreach (var w in watched) if (w.Minimised) minimised++;

        return new Sample(
            now,
            own / wall * 100, ownMem / 1048576.0, ownCommit / 1048576.0,
            GC.GetTotalMemory(false) / 1048576.0, GC.CollectionCount(2),
            dwm / wall * 100, dwmMem / 1048576.0,
            clients, eve / wall * 100, eveMem / 1048576.0, eveWs / 1048576.0, minimised,
            OwnGpu: _gpu.ShareOf(pid => pid == self),
            DwmGpu: _gpu.ShareOf(dwmPids.Contains),
            EveGpu: _gpu.ShareOf(evePids.Contains),
            GpuKnown: _gpu.Unavailable is null,
            PerClient: PerClient(watched, perEve, wall),
            CardGpu: _gpu.Card,
            EveCommitMb: eveCommit / 1048576.0,
            RamUsedMb: machine.RamUsedMb, CommitMb: machine.CommitMb,
            CommitLimitMb: machine.LimitMb, CommitCeilingMb: machine.CeilingMb);
    }

    /// <summary>
    /// The machine's memory as Windows counts it: RAM in use, the commit charge,
    /// the limit it stands under now, and what that limit can grow to. Zeros
    /// when Windows would not say - the readings then carry no memory warning.
    /// </summary>
    private (double RamUsedMb, double CommitMb, double LimitMb, double CeilingMb) Machine()
    {
        var status = new NativeMethods.MEMORYSTATUSEX
        {
            dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>(),
        };
        if (!NativeMethods.GlobalMemoryStatusEx(ref status)) return (0, 0, 0, 0);

        const double Mb = 1048576.0;
        var ram = status.ullTotalPhys / Mb;
        var limit = status.ullTotalPageFile / Mb;
        var ceiling = _pagingFiles is null ? limit : MemoryLimit.Ceiling(_pagingFiles, ram, limit);
        return ((status.ullTotalPhys - status.ullAvailPhys) / Mb,
                (status.ullTotalPageFile - status.ullAvailPageFile) / Mb,
                limit, ceiling);
    }

    /// <summary>The client in front drawing like one that is not (see <see cref="FrontStall"/>): said in both logs, like the card's limit.</summary>
    private void WatchFront(Sample sample)
    {
        if (!sample.GpuKnown || sample.PerClient is null) return;
        var line = _stall.Note(sample.PerClient.Select(c => (c.Pid, c.Name, c.Gpu, c.Cores, c.Front && !c.Minimised)).ToList());
        if (line is null) return;

        DevLog.Note("meter", line);
        try { File.AppendAllText(LogPath, $"{sample.At.ToLocalTime():yyyy-MM-dd HH:mm:ss}  ** {line}{Environment.NewLine}"); }
        catch (Exception caught) { ExceptionWatch.Caught(caught); }
    }

    /// <summary>Memory near its ceiling: said once when it starts and once when it ends, in both logs, like the card's limit.</summary>
    private void WatchMemory(Sample sample)
    {
        var line = _memory.Note(sample.At, sample.CommitMb, sample.CommitCeilingMb);
        if (line is null) return;

        DevLog.Note("meter", line);
        try { File.AppendAllText(LogPath, $"{sample.At.ToLocalTime():yyyy-MM-dd HH:mm:ss}  ** {line}{Environment.NewLine}"); }
        catch (Exception caught) { ExceptionWatch.Caught(caught); }
    }

    /// <summary>
    /// The card at its limit, said once when it starts and once when it ends:
    /// in the dev log, and in the resource log between the readings, so the
    /// moment stands among the numbers around it.
    /// </summary>
    private void WatchLimit(Sample sample)
    {
        if (!sample.GpuKnown) return;
        var line = _limit.Note(sample.At, sample.CardGpu,
            (sample.PerClient ?? Array.Empty<ClientSample>()).Select(c => (c.Name, c.Gpu)));
        if (line is null) return;

        DevLog.Note("meter", line);
        try { File.AppendAllText(LogPath, $"{sample.At.ToLocalTime():yyyy-MM-dd HH:mm:ss}  ** {line}{Environment.NewLine}"); }
        catch (Exception caught) { ExceptionWatch.Caught(caught); }
    }

    /// <summary>One line's worth for each client the host knows and the snapshot saw, by name.</summary>
    private List<ClientSample> PerClient(List<(Watched Who, bool Minimised, bool Front)> watched,
                                         Dictionary<int, (double Cpu, long Memory, long Commit)> perEve, double wall)
    {
        var result = new List<ClientSample>();
        foreach (var (who, minimised, front) in watched)
        {
            if (!perEve.TryGetValue(who.Pid, out var used)) continue;
            var cpu = used.Cpu / wall * 100;
            result.Add(new ClientSample(
                who.Name.Length > 0 ? who.Name : "(no pilot)", who.Pid,
                cpu, cpu / 100 * Environment.ProcessorCount, used.Memory / 1048576.0,
                _gpu.ShareOf(pid => pid == who.Pid), minimised, front, used.Commit / 1048576.0));
        }
        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>The clients now, each with whether its window is down - the benchmark signal for "minimise inactive" - and whether it is in front.</summary>
    private List<(Watched Who, bool Minimised, bool Front)> Watching()
    {
        var result = new List<(Watched, bool, bool)>();
        try
        {
            var front = NativeMethods.GetForegroundWindow();
            foreach (var who in Clients?.Invoke() ?? Array.Empty<Watched>())
                result.Add((who,
                    who.Window != IntPtr.Zero && NativeMethods.IsIconic(who.Window),
                    who.Window != IntPtr.Zero && who.Window == front));
        }
        catch (Exception caught)
        {
            ExceptionWatch.Caught(caught);
        }
        return result;
    }

    // ---- the log -----------------------------------------------------------

    private static readonly string Heads =
        $"{"time",-20}{"octo cpu%",10}{"octo MB",9}{"commit MB",10}{"heap MB",9}{"gen2",6}" +
        $"{"dwm cpu%",10}{"dwm MB",8}{"clients",9}{"eve cpu%",10}{"eve MB",9}{"eve ws MB",11}{"min",6}" +
        $"{"octo gpu%",10}{"dwm gpu%",10}{"eve gpu%",10}{"card gpu%",11}" +
        $"{"eve commit MB",14}{"ram used MB",12}{"commit MB",10}{"limit MB",9}{"can grow MB",12}";

    /// <summary>How big the file grows before it is moved aside: a few hours with a dozen clients, small enough to paste into a chat.</summary>
    private const long Cap = 2 << 20;

    /// <summary>Lines written since the size was last looked at.</summary>
    private static int _written;

    /// <summary>
    /// Moves a full file aside as .old, and the .old before it into the history
    /// folder (see <see cref="LogArchive"/>), so the hours a question is about
    /// are still there days later.
    /// </summary>
    private static void Roll()
    {
        try
        {
            if (!File.Exists(LogPath) || new FileInfo(LogPath).Length < Cap) return;
            var previous = LogPath + ".old";
            LogArchive.Take(previous);
            if (File.Exists(previous)) File.Delete(previous);
            File.Move(LogPath, previous);
        }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException)
        {
            // Held open by a reader; it grows a little longer.
        }
    }

    /// <summary>
    /// Writes the column heads at every start, so a file that spans a build
    /// with other columns still says what each one is.
    /// </summary>
    private static void OpenLog()
    {
        try
        {
            Directory.CreateDirectory(Storage.Folder);
            Roll();

            File.AppendAllText(LogPath,
                $"--- started {DateTime.Now:yyyy-MM-dd HH:mm:ss}, {Environment.ProcessorCount} cores, {Branding.Version}; " +
                $"cpu is % of the whole processor, gpu % of the busiest graphics engine, card gpu% the whole card with everything on it, MB is Task Manager's memory (private working set); " +
                $"commit is what was asked of Windows (Task Manager's commit size: RAM, page file and compressed together), limit what Windows hands out now, can grow what it may reach as the page file grows; " +
                $"under each reading a line per client: '>' pilot, cpu%, cores (1.00 = one core full: EVE draws on one), MB, commit MB, gpu%, min (minimised) or front{Environment.NewLine}" +
                Heads + Environment.NewLine);
        }
        catch (Exception caught)
        {
            ExceptionWatch.Caught(caught);
            // No log is a missing convenience, not a fault.
        }
    }

    private static void Log(Sample s)
    {
        try
        {
            if (++_written % 360 == 0) Roll();   // once an hour
            File.AppendAllText(LogPath, Lines(s));
        }
        catch (Exception caught)
        {
            ExceptionWatch.Caught(caught);
        }
    }

    /// <summary>The reading as the log writes it: the totals, then a line per client.</summary>
    internal static string Lines(Sample s)
    {
        var text = new System.Text.StringBuilder(
                $"{s.At.ToLocalTime():yyyy-MM-dd HH:mm:ss}  " +
                $"{s.OwnCpu,10:F2}{s.OwnMemoryMb,9:F0}{s.OwnCommitMb,10:F0}{s.HeapMb,9:F0}{s.Gen2,6}" +
                $"{s.DwmCpu,10:F2}{s.DwmMemoryMb,8:F0}{s.Clients,9}{s.EveCpu,10:F1}{s.EveMemoryMb,9:F0}{s.EveWorkingSetMb,11:F0}{s.Minimised,6}" +
                (s.GpuKnown ? $"{s.OwnGpu,10:F1}{s.DwmGpu,10:F1}{s.EveGpu,10:F1}{s.CardGpu,11:F1}" : $"{"-",10}{"-",10}{"-",10}{"-",11}") +
                $"{s.EveCommitMb,14:F0}{s.RamUsedMb,12:F0}{s.CommitMb,10:F0}{s.CommitLimitMb,9:F0}{s.CommitCeilingMb,12:F0}" +
                Environment.NewLine);

        foreach (var c in s.PerClient ?? Array.Empty<ClientSample>())
        {
            var name = c.Name.Length > 24 ? c.Name[..24] : c.Name;
            text.Append($"{"",20}> {name,-24}")
                .Append($"{"cpu%",6}{c.Cpu,6:F1}{"cores",7}{c.Cores,5:F2}{"MB",4}{c.MemoryMb,7:F0}{"commit",8}{c.CommitMb,7:F0}")
                .Append(s.GpuKnown ? $"{"gpu%",6}{c.Gpu,6:F1}" : $"{"gpu%",6}{"-",6}")
                .Append(c.Minimised ? "  min" : c.Front ? "  front" : "")
                .Append(Environment.NewLine);
        }
        return text.ToString();
    }

    public void Dispose() => _stop.Cancel();
}
