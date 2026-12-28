using System;
using System.Collections.Generic;
using System.Text;

namespace OctoPreview.ClientSettings;

/// <summary>One top-level part of a settings file: its name, how much of the file it is, and what it holds.</summary>
/// <param name="Items">How many entries the section has.</param>
/// <param name="Inner">For every entry that holds a collection, how many things are in it.</param>
public sealed record MarshalSection(string Name, int Bytes, int Items, IReadOnlyDictionary<string, int> Inner)
{
    /// <summary>The size of one named collection in this section, or zero when it is not there.</summary>
    public int Count(string entry) => Inner.TryGetValue(entry, out var n) ? n : 0;
}

/// <summary>
/// Reads the game's settings files, and only reads them.
///
/// core_char_*.dat and core_user_*.dat are streams in the serialisation the
/// client uses for its own Python objects: a '~', a count of shared objects,
/// one dictionary of sections, and a table for the shared objects at the end.
/// This walks that structure far enough to say what a file contains - which
/// sections, how big, how many windows or overview presets - and to say
/// whether the file is whole.
///
/// It never writes one. The tool moves settings between characters by copying
/// whole files the client itself wrote, which is what players have done by
/// hand for as long as the files have existed; composing a file of our own
/// would be a different act, and a client fed a stream it did not write is
/// not something to find out about on a tester's account.
///
/// "Whole" is checked to the byte: the sections must end exactly where the
/// shared-object table begins. Every settings file on the owner's machine -
/// 137 of them across four installations - passes; a file caught half-written
/// or cut short does not, and is not spread to twenty characters.
/// </summary>
public static class BlueMarshal
{
    private const byte Header = 0x7E;
    private const int MaxDepth = 256;

    /// <summary>A reference to a shared object, resolved once the whole stream has been read.</summary>
    private sealed record Shared(int Slot);

    /// <summary>A dictionary, kept as pairs because a key may itself be a shared reference.</summary>
    private sealed class Table
    {
        public readonly List<KeyValuePair<object?, object?>> Pairs = new();
    }

    private sealed class Reader
    {
        public readonly byte[] Data;
        public int At;
        public readonly List<object?> Saved = new();

        public Reader(byte[] data) { Data = data; }

        public byte Byte()
        {
            if (At >= Data.Length) throw new FormatException("the file ends in the middle of a value");
            return Data[At++];
        }

        public int Size()
        {
            int n = Byte();
            if (n != 0xFF) return n;
            var wide = BitConverter.ToUInt32(Take(4));
            if (wide > int.MaxValue) throw new FormatException("a length that cannot be real");
            return (int)wide;
        }

        public ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || At + count > Data.Length) throw new FormatException("the file ends in the middle of a value");
            var span = new ReadOnlySpan<byte>(Data, At, count);
            At += count;
            return span;
        }
    }

    /// <summary>
    /// The sections of a settings file, in the order the client wrote them.
    /// Throws <see cref="FormatException"/> for anything that is not a whole,
    /// well-formed file.
    /// </summary>
    public static IReadOnlyList<MarshalSection> Sections(byte[] data)
    {
        if (data.Length < 6 || data[0] != Header) throw new FormatException("not a settings file");

        var shared = BitConverter.ToUInt32(data, 1);
        if (shared > (uint)(data.Length / 4)) throw new FormatException("the shared-object count cannot be real");

        var tableAt = data.Length - 4 * (int)shared;
        var reader = new Reader(data) { At = 5 };

        try
        {
            if ((reader.Byte() & 0x3F) != 0x16) throw new FormatException("the file does not start with its sections");

            var count = reader.Size();
            var raw = new List<(object? Key, object? Value, int Bytes)>(count);
            for (var i = 0; i < count; i++)
            {
                var start = reader.At;
                var value = Load(reader, 0);
                var key = Load(reader, 0);
                raw.Add((key, value, reader.At - start));
            }

            if (reader.At != tableAt) throw new FormatException("the file is not whole: its sections and its table do not meet");
            if (reader.Saved.Count > shared) throw new FormatException("more shared objects than the file declares");

            // Slot numbers are 1-based and listed in the order the objects appear.
            var slots = new Dictionary<int, object?>();
            for (var i = 0; i < reader.Saved.Count; i++)
                slots[(int)BitConverter.ToUInt32(data, tableAt + 4 * i)] = reader.Saved[i];

            object? Resolve(object? value)
            {
                for (var hops = 0; value is Shared link && hops < 8; hops++)
                    value = slots.TryGetValue(link.Slot, out var target) ? target : null;
                return value;
            }

            var sections = new List<MarshalSection>(raw.Count);
            foreach (var (key, value, bytes) in raw)
            {
                var name = Resolve(key) as string ?? "?";
                var inner = new Dictionary<string, int>(StringComparer.Ordinal);
                var items = 0;

                if (Resolve(value) is Table table)
                {
                    items = table.Pairs.Count;
                    foreach (var pair in table.Pairs)
                    {
                        if (Resolve(pair.Key) is not string entry) continue;

                        // A setting is stored as (when it was set, what it is).
                        var held = Resolve(pair.Value);
                        if (held is object?[] { Length: 2 } stamped) held = Resolve(stamped[1]);

                        var size = held switch
                        {
                            Table t => t.Pairs.Count,
                            object?[] a => a.Length,
                            _ => -1,
                        };
                        if (size >= 0) inner[entry] = size;
                    }
                }

                sections.Add(new MarshalSection(name, bytes, items, inner));
            }

            return sections;
        }
        catch (FormatException caught) { Diagnostics.ExceptionWatch.Caught(caught); throw; }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException or DecoderFallbackException)
        {
            throw new FormatException("the file is damaged", ex);
        }
    }

    /// <summary>Whether the file is a whole settings file. Null when it is; otherwise what is wrong with it.</summary>
    public static string? Problem(byte[] data)
    {
        try { Sections(data); return null; }
        catch (FormatException ex) { return ex.Message; }
    }

    private static object? Load(Reader r, int depth)
    {
        if (depth > MaxDepth) throw new FormatException("nested deeper than any settings file is");

        var op = r.Byte();
        var slot = -1;
        if ((op & 0x40) != 0)
        {
            // The slot is claimed when the object starts, before its contents.
            slot = r.Saved.Count;
            r.Saved.Add(null);
        }

        var value = LoadBody(r, op & 0x3F, depth);
        if (slot >= 0) r.Saved[slot] = value;
        return value;
    }

    private static object? LoadBody(Reader r, int op, int depth)
    {
        switch (op)
        {
            case 0x01: return null;                                            // None
            case 0x02: return Latin(r.Take(r.Size()));                         // a global's name
            case 0x03: return BitConverter.ToInt64(r.Take(8));
            case 0x04: return (long)BitConverter.ToInt32(r.Take(4));
            case 0x05: return (long)BitConverter.ToInt16(r.Take(2));
            case 0x06: return (long)(sbyte)r.Byte();
            case 0x07: return -1L;
            case 0x08: return 0L;
            case 0x09: return 1L;
            case 0x0A: return BitConverter.ToDouble(r.Take(8));
            case 0x0B: return 0.0;
            case 0x0D: r.Take(r.Size()); return Opaque;                        // a buffer
            case 0x0E: return "";
            case 0x0F: return Latin(r.Take(1));
            case 0x10: return Latin(r.Take(r.Size()));
            case 0x11: r.Byte(); return Opaque;                                // an entry of the client's string table
            case 0x12: return Encoding.Unicode.GetString(r.Take(checked(r.Size() * 2)));
            case 0x13: return Latin(r.Take(r.Size()));
            case 0x14:
            case 0x15: return Many(r, r.Size(), depth);
            case 0x16:
            {
                var count = r.Size();
                var table = new Table();
                for (var i = 0; i < count; i++)
                {
                    var value = Load(r, depth + 1);
                    var key = Load(r, depth + 1);
                    table.Pairs.Add(new(key, value));
                }
                return table;
            }
            case 0x17: Load(r, depth + 1); Load(r, depth + 1); return Opaque;  // an object: its type, its state
            case 0x19: Load(r, depth + 1); return Opaque;
            case 0x1B: return new Shared(r.Size());
            case 0x1C: r.Take(4); return Load(r, depth + 1);                   // a checksummed stream
            case 0x1F: return true;
            case 0x20: return false;
            case 0x21: r.Take(r.Size()); return Opaque;                        // a pickle
            case 0x22:
            case 0x23:
            {
                Load(r, depth + 1);                                            // header
                while (Peek(r) != 0x2D) Load(r, depth + 1);
                r.At++;
                while (Peek(r) != 0x2D) { Load(r, depth + 1); Load(r, depth + 1); }
                r.At++;
                return Opaque;
            }
            case 0x24: return Array.Empty<object?>();
            case 0x25: return Many(r, 1, depth);
            case 0x26: return Array.Empty<object?>();
            case 0x27: return Many(r, 1, depth);
            case 0x28: return "";
            case 0x29: return Encoding.Unicode.GetString(r.Take(2));
            case 0x2B: r.Take(r.Size()); return Opaque;                        // a nested stream
            case 0x2C: return Many(r, 2, depth);
            case 0x2E: return Encoding.UTF8.GetString(r.Take(r.Size()));
            case 0x2F: r.Take(r.Size()); return Opaque;                        // an integer of any length
            default: throw new FormatException($"an element this reader does not know (0x{op:X2})");
        }
    }

    /// <summary>Something that is there and is none of this reader's business.</summary>
    private static readonly object Opaque = new();

    private static byte Peek(Reader r)
    {
        if (r.At >= r.Data.Length) throw new FormatException("the file ends in the middle of a value");
        return r.Data[r.At];
    }

    private static object?[] Many(Reader r, int count, int depth)
    {
        if (count > r.Data.Length) throw new FormatException("a length that cannot be real");
        var items = new object?[count];
        for (var i = 0; i < count; i++) items[i] = Load(r, depth + 1);
        return items;
    }

    private static string Latin(ReadOnlySpan<byte> bytes) => Encoding.Latin1.GetString(bytes);
}
