using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace OctoPreview.Logs.Index;

/// <summary>
/// The whole log folder, in memory, in a shape you can filter in a few milliseconds.
///
/// One name table serves every slot - pilots, weapons, systems, channels - because
/// the same string genuinely does appear in several roles (a system name shows up
/// as a location and inside a structure's name) and deduplicating across roles is
/// free once ids are shared.
///
/// A snapshot, not a copy. <see cref="Records"/> and <see cref="Text"/> are the
/// builder's own buffers, which run past <see cref="Count"/> and
/// <see cref="TextLength"/> so the next refresh can append in place without
/// copying half a gigabyte. Everything below those marks never changes once
/// handed out, so a search that started on an older snapshot finishes on it.
/// </summary>
public sealed class LogIndex
{
    public LogRecord[] Records { get; internal set; } = Array.Empty<LogRecord>();

    /// <summary>How much of <see cref="Records"/> belongs to this snapshot.</summary>
    public int Count { get; internal set; }

    public NameTable Names { get; internal set; } = new();

    /// <summary>Display text of every record, UTF-8, back to back.</summary>
    public byte[] Text { get; internal set; } = Array.Empty<byte>();

    /// <summary>How much of <see cref="Text"/> belongs to this snapshot.</summary>
    public int TextLength { get; internal set; }

    /// <summary>Ids seen in each slot, for the pickers and for autocomplete.</summary>
    public int[] CharacterIds { get; internal set; } = Array.Empty<int>();
    public int[] ChannelIds   { get; internal set; } = Array.Empty<int>();
    public int[] SystemIds    { get; internal set; } = Array.Empty<int>();

    public DateTime First { get; internal set; }
    public DateTime Last  { get; internal set; }

    /// <summary>How many records there are to show: all of them, since a report holds only what was asked for.</summary>
    public int Visible { get; internal set; }

    public string TextOf(int recordIndex)
    {
        ref var r = ref Records[recordIndex];
        return r.TextLength == 0 ? "" : Encoding.UTF8.GetString(Text, r.TextOffset, r.TextLength);
    }

    public string NameOf(int id) => Names[id];

    public IEnumerable<string> Characters => CharacterIds.Select(id => Names[id]).OrderBy(x => x);
    public IEnumerable<string> Systems    => SystemIds.Select(id => Names[id]).OrderBy(x => x);
}
