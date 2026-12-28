using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace OctoPreview.ClientSettings;

/// <summary>
/// One element of a settings file, kept whole enough to be written back.
/// Leaves keep their bytes as the client wrote them; containers keep their
/// children; a reference to a shared object keeps the object it points to.
/// </summary>
public sealed class MarshalNode
{
    /// <summary>The element's code as written, without the "shared" bit.</summary>
    public byte Op { get; init; }

    /// <summary>Whether the client saved it for later references.</summary>
    public bool Shared { get; init; }

    /// <summary>For a leaf: everything after the code, length included.</summary>
    public byte[]? Raw { get; init; }

    /// <summary>For a tuple, a list, an object's parts, a checked stream's content, a reduce's header and items.</summary>
    public List<MarshalNode>? Items { get; init; }

    /// <summary>For a dictionary (and a reduce's dictionary part): key and value.</summary>
    public List<(MarshalNode Key, MarshalNode Value)>? Pairs { get; init; }

    /// <summary>For a checked stream: the four bytes before its content.</summary>
    public byte[]? Prefix { get; init; }

    /// <summary>For a reference: the slot it named, and the object in it once the file is read.</summary>
    public int Slot { get; init; }
    public MarshalNode? Target { get; set; }

    public int Kind => Op & 0x3F;

    /// <summary>The element itself: a reference stands for what it points to.</summary>
    public MarshalNode Real()
    {
        var node = this;
        for (var hops = 0; node.Kind == 0x1B && node.Target is not null && hops < 8; hops++) node = node.Target;
        return node;
    }

    /// <summary>Text or a whole number as text, for comparing keys; null for anything else.</summary>
    public string? Text()
    {
        var node = Real();
        var raw = node.Raw;
        switch (node.Kind)
        {
            case 0x02: case 0x10: case 0x13: return Encoding.Latin1.GetString(raw!, SizeLength(raw!), raw!.Length - SizeLength(raw!));
            case 0x0E: case 0x28: return "";
            case 0x0F: return Encoding.Latin1.GetString(raw!);
            case 0x12: return Encoding.Unicode.GetString(raw!, SizeLength(raw!), raw!.Length - SizeLength(raw!));
            case 0x29: return Encoding.Unicode.GetString(raw!);
            case 0x2E: return Encoding.UTF8.GetString(raw!, SizeLength(raw!), raw!.Length - SizeLength(raw!));
            case 0x03: return BitConverter.ToInt64(raw!).ToString();
            case 0x04: return BitConverter.ToInt32(raw!).ToString();
            case 0x05: return BitConverter.ToInt16(raw!).ToString();
            case 0x06: return ((sbyte)raw![0]).ToString();
            case 0x07: return "-1";
            case 0x08: return "0";
            case 0x09: return "1";
            default: return null;
        }
    }

    /// <summary>The dictionary this stands for: itself, or the value of a (when it was set, what it is) pair.</summary>
    public MarshalNode? Table()
    {
        var node = Real();
        if (node.Kind == 0x16) return node;
        if (node.Items is { Count: 2 } pair && node.Kind is 0x14 or 0x15 or 0x2C && pair[1].Real() is { Kind: 0x16 } inner) return inner;
        return null;
    }

    /// <summary>The value under a text key of a dictionary.</summary>
    public MarshalNode? this[string key]
    {
        get
        {
            if (Real().Pairs is not { } pairs) return null;
            foreach (var (k, v) in pairs)
                if (k.Text() == key) return v;
            return null;
        }
    }

    private static int SizeLength(byte[] raw) => raw.Length > 0 && raw[0] == 0xFF ? 5 : 1;
}

/// <summary>
/// Reads a settings file into <see cref="MarshalNode"/>s and writes them back.
/// <see cref="BlueMarshal"/> only reads, for the check that a file is whole;
/// this is for the one place a file is composed - a pilot's own chat windows
/// kept under the reference's layout (owner, 08.12).
///
/// Shared objects are written again in the order they appear, numbered from
/// one, so a file written here holds the same values as the one read but not
/// the same bytes. Written twice, it is the same bytes.
/// </summary>
public static class MarshalTree
{
    private const byte Header = 0x7E;
    private const int MaxDepth = 256;

    public static MarshalNode Read(byte[] data)
    {
        if (data.Length < 6 || data[0] != Header) throw new FormatException("not a settings file");
        var shared = BitConverter.ToUInt32(data, 1);
        if (shared > (uint)(data.Length / 4)) throw new FormatException("the shared-object count cannot be real");
        var tableAt = data.Length - 4 * (int)shared;

        var reader = new Reader(data) { At = 5 };
        try
        {
            var root = reader.Load(0);
            if (root.Kind != 0x16) throw new FormatException("the file does not start with its sections");
            if (reader.At != tableAt) throw new FormatException("the file is not whole: its sections and its table do not meet");
            if (reader.Saved.Count > shared) throw new FormatException("more shared objects than the file declares");

            var slots = new Dictionary<int, MarshalNode>();
            for (var i = 0; i < reader.Saved.Count; i++)
                slots[(int)BitConverter.ToUInt32(data, tableAt + 4 * i)] = reader.Saved[i]!;
            foreach (var link in reader.Links)
                link.Target = slots.TryGetValue(link.Slot, out var target) ? target : throw new FormatException("a reference to nothing");
            return root;
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException or DecoderFallbackException)
        {
            throw new FormatException("the file is damaged", ex);
        }
    }

    public static byte[] Write(MarshalNode root)
    {
        var writer = new Writer();
        writer.Put(root, 0);

        using var file = new MemoryStream();
        file.WriteByte(Header);
        file.Write(BitConverter.GetBytes((uint)writer.Count));
        writer.Body.WriteTo(file);
        for (var slot = 1; slot <= writer.Count; slot++) file.Write(BitConverter.GetBytes((uint)slot));
        return file.ToArray();
    }

    private sealed class Reader
    {
        private readonly byte[] _data;
        public int At;
        public readonly List<MarshalNode?> Saved = new();
        public readonly List<MarshalNode> Links = new();

        public Reader(byte[] data) { _data = data; }

        private byte Byte()
        {
            if (At >= _data.Length) throw new FormatException("the file ends in the middle of a value");
            return _data[At++];
        }

        private byte Peek()
        {
            if (At >= _data.Length) throw new FormatException("the file ends in the middle of a value");
            return _data[At];
        }

        private int Size()
        {
            int n = Byte();
            if (n != 0xFF) return n;
            var wide = BitConverter.ToUInt32(Take(4));
            if (wide > int.MaxValue) throw new FormatException("a length that cannot be real");
            return (int)wide;
        }

        private ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || At + count > _data.Length) throw new FormatException("the file ends in the middle of a value");
            var span = new ReadOnlySpan<byte>(_data, At, count);
            At += count;
            return span;
        }

        /// <summary>A leaf: what follows its code, whatever reading it took.</summary>
        private MarshalNode Leaf(byte op, bool shared, Action read)
        {
            var start = At;
            read();
            return new MarshalNode { Op = op, Shared = shared, Raw = _data[start..At] };
        }

        public MarshalNode Load(int depth)
        {
            if (depth > MaxDepth) throw new FormatException("nested deeper than any settings file is");

            var code = Byte();
            var shared = (code & 0x40) != 0;
            var op = (byte)(code & ~0x40);
            var slot = -1;
            if (shared)
            {
                slot = Saved.Count;
                Saved.Add(null);
            }

            var node = Body(op, shared, depth);
            if (slot >= 0) Saved[slot] = node;
            return node;
        }

        private MarshalNode Body(byte op, bool shared, int depth)
        {
            switch (op & 0x3F)
            {
                case 0x01: case 0x07: case 0x08: case 0x09: case 0x0B: case 0x0E:
                case 0x1F: case 0x20: case 0x24: case 0x26: case 0x28:
                    return Leaf(op, shared, () => { });
                case 0x03: case 0x0A: return Leaf(op, shared, () => Take(8));
                case 0x04: return Leaf(op, shared, () => Take(4));
                case 0x05: case 0x29: return Leaf(op, shared, () => Take(2));
                case 0x06: case 0x0F: case 0x11: return Leaf(op, shared, () => Take(1));
                case 0x02: case 0x0D: case 0x10: case 0x13: case 0x21: case 0x2B: case 0x2E: case 0x2F:
                    return Leaf(op, shared, () => Take(Size()));
                case 0x12: return Leaf(op, shared, () => Take(checked(Size() * 2)));
                case 0x14: case 0x15: return Many(op, shared, Size(), depth);
                case 0x25: case 0x27: return Many(op, shared, 1, depth);
                case 0x2C: return Many(op, shared, 2, depth);
                case 0x16:
                {
                    var count = Size();
                    if (count > _data.Length) throw new FormatException("a length that cannot be real");
                    var pairs = new List<(MarshalNode, MarshalNode)>(count);
                    for (var i = 0; i < count; i++)
                    {
                        var value = Load(depth + 1);
                        var key = Load(depth + 1);
                        pairs.Add((key, value));
                    }
                    return new MarshalNode { Op = op, Shared = shared, Pairs = pairs };
                }
                case 0x17: return Many(op, shared, 2, depth);
                case 0x19: return Many(op, shared, 1, depth);
                case 0x1B:
                {
                    var link = new MarshalNode { Op = op, Shared = shared, Slot = Size() };
                    Links.Add(link);
                    return link;
                }
                case 0x1C:
                {
                    var prefix = Take(4).ToArray();
                    return new MarshalNode { Op = op, Shared = shared, Prefix = prefix, Items = new() { Load(depth + 1) } };
                }
                case 0x22: case 0x23:
                {
                    var items = new List<MarshalNode> { Load(depth + 1) };
                    while (Peek() != 0x2D) items.Add(Load(depth + 1));
                    At++;
                    var pairs = new List<(MarshalNode, MarshalNode)>();
                    while (Peek() != 0x2D) { var first = Load(depth + 1); var second = Load(depth + 1); pairs.Add((first, second)); }
                    At++;
                    return new MarshalNode { Op = op, Shared = shared, Items = items, Pairs = pairs };
                }
                default: throw new FormatException($"an element this reader does not know (0x{op & 0x3F:X2})");
            }
        }

        private MarshalNode Many(byte op, bool shared, int count, int depth)
        {
            if (count > _data.Length) throw new FormatException("a length that cannot be real");
            var items = new List<MarshalNode>(count);
            for (var i = 0; i < count; i++) items.Add(Load(depth + 1));
            return new MarshalNode { Op = op, Shared = shared, Items = items };
        }
    }

    private sealed class Writer
    {
        public readonly MemoryStream Body = new();
        public int Count;
        private readonly Dictionary<MarshalNode, int> _slots = new(ReferenceEqualityComparer.Instance);

        private void Size(int n)
        {
            if (n < 0xFF) { Body.WriteByte((byte)n); return; }
            Body.WriteByte(0xFF);
            Body.Write(BitConverter.GetBytes((uint)n));
        }

        public void Put(MarshalNode node, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("nested deeper than any settings file is");

            if (node.Kind == 0x1B)
            {
                // A reference names a slot of this file; what it pointed to in
                // the file it came from is written here in full the first time.
                var target = node.Target ?? throw new FormatException("a reference to nothing");
                if (_slots.TryGetValue(target, out var known)) { Body.WriteByte(0x1B); Size(known); }
                else Put(target, depth + 1);
                return;
            }

            if (node.Shared)
            {
                if (_slots.TryGetValue(node, out var known)) { Body.WriteByte(0x1B); Size(known); return; }
                _slots[node] = ++Count;
                Body.WriteByte((byte)(node.Op | 0x40));
            }
            else Body.WriteByte(node.Op);

            switch (node.Kind)
            {
                case 0x14: case 0x15:
                    Size(node.Items!.Count);
                    foreach (var item in node.Items) Put(item, depth + 1);
                    return;
                case 0x25: case 0x27: case 0x2C: case 0x17: case 0x19:
                    foreach (var item in node.Items!) Put(item, depth + 1);
                    return;
                case 0x16:
                    Size(node.Pairs!.Count);
                    foreach (var (key, value) in node.Pairs) { Put(value, depth + 1); Put(key, depth + 1); }
                    return;
                case 0x1C:
                    Body.Write(node.Prefix!);
                    Put(node.Items![0], depth + 1);
                    return;
                case 0x22: case 0x23:
                    foreach (var item in node.Items!) Put(item, depth + 1);
                    Body.WriteByte(0x2D);
                    foreach (var (first, second) in node.Pairs!) { Put(first, depth + 1); Put(second, depth + 1); }
                    Body.WriteByte(0x2D);
                    return;
                default:
                    Body.Write(node.Raw!);
                    return;
            }
        }
    }
}
