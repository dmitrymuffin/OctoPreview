using System;
using System.IO;
using System.Text;
using OctoPreview.Logs;

namespace OctoPreview.Diagnostics;

/// <summary>
/// A line per parsed gamelog event, while the player has it switched on.
///
/// Built for one question that used to be unanswerable from a tester's chair:
/// "is the tool seeing my jumps at all?" The current-system label only shows up
/// after a real jump or undock, so when it stays blank there is no way to tell a
/// client that logs nothing from a parser that does not recognise the line. This
/// writes the two apart - a jump that lands here with no system after the arrow
/// is a parse gap; a jump that never lands here is a client not writing it, or
/// the tool not tailing it.
///
/// Off by default and capped, because in normal use nobody wants every combat
/// line on disk. On, it is the first thing to switch on before jumping a gate.
/// </summary>
public static class EventLog
{
    public static string LogPath => Path.Combine(Storage.Folder, "events.log");

    /// <summary>Whether lines are being written. Set from the config at startup, and from the switch.</summary>
    public static bool Enabled { get; set; }

    /// <summary>Rolled at the same size as the other logs: a session's worth, sendable by hand.</summary>
    private const long Cap = 512 * 1024;

    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>
    /// Writes one event, when logging is on. Composed here, written by the log
    /// thread: this is called once per parsed line, on the UI thread.
    /// </summary>
    public static void Note(LogEvent ev)
    {
        if (!Enabled) return;

        Lines.Add(Compose(ev));
    }

    /// <summary>
    /// A system named by the Local banner rather than the game log - the source
    /// that works through a wormhole. Written the same way, so both show side by
    /// side when a tester is working out why a label is blank.
    /// </summary>
    public static void NoteSystem(string character, string system, DateTime when)
    {
        if (!Enabled) return;

        Lines.Add($"{when:HH:mm:ss}  {character,-18}  Local  -> {Blank(system, "(no system)")}");
    }

    /// <summary>Lines on their way, written in batches by the log thread; see <see cref="LineBatch"/>.</summary>
    private static readonly LineBatch Lines = new(text =>
    {
        Ensure();
        Roll();
        File.AppendAllText(LogPath, text, Utf8);
    });

    /// <summary>
    /// Starts the file fresh with a header saying how to read it. Called the
    /// moment the switch goes on, so the tester opens a file that explains itself.
    /// </summary>
    public static void Begin()
    {
        var header =
            $"=== OctoPreview events - {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===" + Environment.NewLine +
            "Every parsed gamelog line lands here. jump/undock carry the system after ->;" + Environment.NewLine +
            "a jump with nothing after -> is a line the parser did not recognise, and no" + Environment.NewLine +
            "line at all after you jump a gate means the tool is not seeing that client's log." + Environment.NewLine +
            Environment.NewLine;
        LogQueue.Post(() =>
        {
            Ensure();
            KeepPrevious();
            File.WriteAllText(LogPath, header, Utf8);
        });
    }

    /// <summary>
    /// One line: time, pilot, kind, and the detail that matters for the kind.
    /// Jump and undock put the system after the arrow; everything else shows its
    /// actor and module, so a line the parser mis-labelled is visible for what it is.
    /// </summary>
    private static string Compose(LogEvent ev)
    {
        var detail = ev.Kind switch
        {
            EventKind.Jump or EventKind.Undock => "-> " + Blank(ev.Actor, "(no system)"),
            _ => Join(ev.Actor, ev.Module),
        };

        return $"{ev.Timestamp:HH:mm:ss}  {ev.Character,-18}  {ev.Kind}" +
               (detail.Length > 0 ? "  " + detail : "");
    }

    private static string Blank(string? value, string ifEmpty) =>
        string.IsNullOrWhiteSpace(value) ? ifEmpty : value.Trim();

    private static string Join(string? a, string? b)
    {
        var left = a?.Trim() ?? "";
        var right = b?.Trim() ?? "";
        if (left.Length == 0) return right;
        if (right.Length == 0) return left;
        return left + " / " + right;
    }

    /// <summary>
    /// Moves the previous session's file aside before a new one starts. With the
    /// log always on, starting fresh used to wipe exactly the session a report
    /// is about: the tool falls over, the player starts it again, and the file
    /// that held the fall is gone. Now it is the .old beside the new one, and
    /// the diagnostics zip carries both; the .old before it goes to the
    /// history folder for three days (see <see cref="LogArchive"/>).
    /// </summary>
    private static void KeepPrevious()
    {
        try
        {
            if (!File.Exists(LogPath)) return;
            var previous = LogPath + ".old";
            LogArchive.Take(previous);
            if (File.Exists(previous)) File.Delete(previous);
            File.Move(LogPath, previous);
        }
        catch { /* held by a reader; the new session appends to the old one */ }
    }

    private static bool _ensured;

    private static void Ensure()
    {
        if (_ensured) return;
        var dir = Path.GetDirectoryName(LogPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _ensured = true;
    }

    /// <summary>Moves a full log aside rather than losing the start of the session.</summary>
    private static void Roll()
    {
        try
        {
            var file = new FileInfo(LogPath);
            if (!file.Exists || file.Length < Cap) return;

            var previous = LogPath + ".old";
            LogArchive.Take(previous);
            if (File.Exists(previous)) File.Delete(previous);
            File.Move(LogPath, previous);
        }
        catch
        {
            // Held open by whoever is reading it. It grows a little longer.
        }
    }
}
