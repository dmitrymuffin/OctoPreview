using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OctoPreview.ClientSettings;
using Xunit;
using Xunit.Abstractions;

namespace OctoPreview.Tests.ClientSettings;

/// <summary>
/// «Окна чата не трогать» (owner, 08.12): the source's window layout with the
/// receiving pilot's own chat windows, channels and chat-only stacks, read back
/// whole, and written the same way twice.
/// </summary>
public sealed class ChatWindowsTests
{
    private const string Positions = "windowSizesAndPositions_1";
    private const string Stacks = "stacksWindows";

    private static byte[] Entry(params (string Key, byte[] Value)[] items) =>
        Stream.Stamped(Stream.Dict(items.Select(i => (i.Value, Stream.Str(i.Key))).ToArray()));

    private static byte[] Pilot(
        (string, byte[])[] positions, (string, byte[])[] stacks, (string, byte[])[] ui) =>
        Stream.File(Stream.Dict(
            (Stream.Dict(ui.Select(i => (i.Item2, Stream.Str(i.Item1))).ToArray()), Stream.Str("ui")),
            (Stream.Dict(
                (Entry(positions), Stream.Str(Positions)),
                (Entry(stacks), Stream.Str(Stacks))), Stream.Str("windows"))));

    private static (string, byte[]) P(string key, int n) => (key, Stream.Int(n));
    private static (string, byte[]) S(string key, string n) => (key, Stream.Str(n));

    private static Dictionary<string, string?> Table(byte[] file, params string[] path)
    {
        var node = MarshalTree.Read(file);
        foreach (var step in path) node = node[step]!.Table()!;
        return node.Pairs!.ToDictionary(p => p.Key.Text()!, p => p.Value.Text());
    }

    /// <summary>The source has a mixed stack 89 and a chat stack 77; the receiver has chat stacks 55 and 89.</summary>
    private static (byte[] Source, byte[] Receiver) Two()
    {
        var source = Pilot(
            new[] { P("overview", 1), P("chatchannel_local", 2), P("ChatWindowStack", 3), P("89", 4),
                    P("chatchannel_corp", 5), P("inventory", 6), P("77", 7), P("chatchannel_fleet", 8) },
            new[] { S("chatchannel_corp", "89"), S("inventory", "89"), S("chatchannel_fleet", "77") },
            new[] { S("chatchannels", "source's"), P("inventoryView", 1) });
        var receiver = Pilot(
            new[] { P("overview", 10), P("chatchannel_local", 20), P("chatchannel_player_x", 21), P("55", 22),
                    P("89", 23), P("chatchannel_alliance", 24) },
            new[] { S("chatchannel_player_x", "55"), S("chatchannel_alliance", "89") },
            new[] { S("chatchannels", "receiver's"), P("inventoryView", 2), P("chat_OldChannelsMigrated", 1) });
        return (source, receiver);
    }

    [Fact]
    public void TheSourcesLayoutWithTheReceiversChat()
    {
        var (source, receiver) = Two();
        var made = ChatWindows.Keep(source, receiver);

        Assert.Null(BlueMarshal.Problem(made));
        Assert.Equal(new Dictionary<string, string?>
        {
            ["overview"] = "1", ["89"] = "4", ["inventory"] = "6",              // the source's, its mixed stack included
            ["chatchannel_local"] = "20", ["chatchannel_player_x"] = "21",       // the receiver's chat
            ["55"] = "22", ["chatchannel_alliance"] = "24",                      // its chat stack; 89 is taken
        }, Table(made, "windows", Positions));

        // The alliance channel's stack number is the source's mixed stack: it comes out and keeps its own place.
        Assert.Equal(new Dictionary<string, string?> { ["inventory"] = "89", ["chatchannel_player_x"] = "55" },
            Table(made, "windows", Stacks));

        Assert.Equal(new Dictionary<string, string?>
        {
            ["inventoryView"] = "1", ["chatchannels"] = "receiver's", ["chat_OldChannelsMigrated"] = "1",
        }, Table(made, "ui"));
    }

    [Fact]
    public void WrittenAgainOverItsOwnResultItIsTheSameBytes()
    {
        var (source, receiver) = Two();
        var once = ChatWindows.Keep(source, receiver);

        Assert.Equal(once, ChatWindows.Keep(source, once));
        Assert.Equal(once, MarshalTree.Write(MarshalTree.Read(once)));
    }

    [Fact]
    public void AnObjectSharedFromATakenOutChatWindowIsWrittenWhereItIsStillUsed()
    {
        // The source's local channel holds 42 as a shared object; the overview refers to it.
        var shared = new byte[] { 0x04 | 0x40 }.Concat(BitConverter.GetBytes(42)).ToArray();
        var source = Stream.File(Stream.Dict(
            (Stream.Dict(
                (Stream.Stamped(Stream.Dict(
                    (shared, Stream.Str("chatchannel_local")),
                    (new byte[] { 0x1B, 0x07 }, Stream.Str("overview")))), Stream.Str(Positions))), Stream.Str("windows"))), 7);
        var receiver = Stream.Character("chatchannel_corp");

        var made = ChatWindows.Keep(source, receiver);

        Assert.Equal(new Dictionary<string, string?> { ["overview"] = "42", ["chatchannel_corp"] = "0" },
            Table(made, "windows", Positions));
    }

    [Fact]
    public void AReceiverWithNoFileYetTakesTheSourceWhole()
    {
        using var desk = new Desk();
        desk.Put("core_char_1.dat", Two().Source);
        var found = desk.Found();
        var target = new SettingsFile(2, Path.Combine(desk.Profile, "core_char_2.dat"), 0, DateTime.Now, true);

        var step = SettingsTransfer.Plan(found.Characters.Single(), new[] { target }, null, Array.Empty<SettingsFile>(), keepChat: true).Single();

        Assert.True(step.KeepChat);
        Assert.Equal(Two().Source, SettingsTransfer.Wanted(step, Two().Source));
    }

    [Fact]
    public void TheStandingOrderKeepsTheChatAndAQuietEveningWritesNothing()
    {
        using var desk = new Desk();
        var (source, receiver) = Two();
        desk.Put("core_char_1.dat", source);
        desk.Put("core_char_2.dat", receiver);
        var rule = new OctoPreview.Config.LayoutSyncRule
        {
            Enabled = true, SourceProfile = "c_ccp_eve_tq_tranquility/Default", Reference = "1", Receivers = { "2" },
        };

        var first = LayoutSync.Run(rule, SettingsCatalog.Find(desk.Root), desk.Root, desk.Backups, () => 0, keepChat: true);
        var written = File.ReadAllBytes(Path.Combine(desk.Profile, "core_char_2.dat"));
        var again = LayoutSync.Run(rule, SettingsCatalog.Find(desk.Root), desk.Root, desk.Backups, () => 0, keepChat: true);

        Assert.Equal(SyncOutcome.Done, first.Outcome);
        Assert.Equal("20", Table(written, "windows", Positions)["chatchannel_local"]);
        Assert.Equal("1", Table(written, "windows", Positions)["overview"]);
        Assert.Equal(SyncOutcome.NothingToDo, again.Outcome);
    }

    [Fact]
    public void AReceiverThatDoesNotReadStopsTheTransferBeforeAnythingIsWritten()
    {
        using var desk = new Desk();
        desk.Put("core_char_1.dat", Two().Source);
        var broken = Two().Receiver[..^3];
        desk.Put("core_char_2.dat", broken);
        var found = desk.Found();
        var steps = SettingsTransfer.Plan(found.Characters.Single(c => c.Id == 1), found.Characters.Where(c => c.Id == 2),
            null, Array.Empty<SettingsFile>(), keepChat: true);

        var result = SettingsTransfer.Apply(steps, desk.Root, desk.Backups, () => 0);

        Assert.Equal(TransferError.ChatNotKept, result.Error);
        Assert.Equal("CST-14", result.Problem!.Code);
        Assert.Equal(broken, File.ReadAllBytes(Path.Combine(desk.Profile, "core_char_2.dat")));
    }

    [Theory]
    [InlineData("chatchannel_local", true)]
    [InlineData("chatchannel_player_4ea52f0f7b0411f1afdf00109bd0fa48", true)]
    [InlineData("ChatInvitation_2119612015", true)]
    [InlineData("ChannelSettingsDlg_fleet_1339912319808", true)]
    [InlineData("ChatWindowStack", true)]
    [InlineData("XmppChatChannels", true)]
    [InlineData("overview", false)]
    [InlineData("ActiveShipCargo", false)]
    public void AChatWindowIsKnownByItsName(string window, bool chat) => Assert.Equal(chat, ChatWindows.IsChat(window));
}

/// <summary>
/// Every settings file on a real machine read and written back, and every
/// pilot's file kept under another's: runs only when OCTOPREVIEW_REAL_SETTINGS
/// names the game's settings folder. Reads it; writes nothing there.
/// </summary>
public sealed class RealChatWindowsTests
{
    private readonly ITestOutputHelper _out;
    public RealChatWindowsTests(ITestOutputHelper output) { _out = output; }

    private static string Dump(MarshalNode node, int depth = 0)
    {
        node = node.Real();
        if (depth > 64) return "…";
        var text = new StringBuilder().Append(node.Op.ToString("X2"));
        if (node.Raw is { } raw) text.Append(':').Append(Convert.ToHexString(raw));
        if (node.Prefix is { } prefix) text.Append('^').Append(Convert.ToHexString(prefix));
        if (node.Items is { } items) text.Append('[').AppendJoin(',', items.Select(i => Dump(i, depth + 1))).Append(']');
        if (node.Pairs is { } pairs) text.Append('{').AppendJoin(',', pairs.Select(p => Dump(p.Key, depth + 1) + "=" + Dump(p.Value, depth + 1))).Append('}');
        return text.ToString();
    }

    [Fact]
    public void EveryRealFileReadsBackAndEveryPilotKeepsTheirChat()
    {
        var root = Environment.GetEnvironmentVariable("OCTOPREVIEW_REAL_SETTINGS");
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;

        var files = SettingsCatalog.Find(root).SelectMany(p => p.Characters.Concat(p.Accounts)).ToList();
        foreach (var file in files)
        {
            var bytes = File.ReadAllBytes(file.Path);
            if (BlueMarshal.Problem(bytes) is not null) continue;

            var again = MarshalTree.Write(MarshalTree.Read(bytes));
            Assert.Null(BlueMarshal.Problem(again));
            Assert.True(Dump(MarshalTree.Read(bytes)) == Dump(MarshalTree.Read(again)), file.Path);
            Assert.Equal(again, MarshalTree.Write(MarshalTree.Read(again)));
        }

        var pilots = SettingsCatalog.Find(root).SelectMany(p => p.Characters)
            .Select(c => File.ReadAllBytes(c.Path)).Where(b => BlueMarshal.Problem(b) is null).ToList();
        for (var i = 0; i + 1 < pilots.Count; i++)
        {
            var made = ChatWindows.Keep(pilots[i], pilots[i + 1]);
            Assert.Equal(made, ChatWindows.Keep(pilots[i], made));

            var windows = MarshalTree.Read(made)["windows"]!.Table()!["windowSizesAndPositions_1"]!.Table()!;
            var receiver = MarshalTree.Read(pilots[i + 1])["windows"]!.Table()!["windowSizesAndPositions_1"]!.Table()!;
            var chat = windows.Pairs!.Select(p => p.Key.Text()).Where(k => k is not null && k.StartsWith("chatchannel_")).ToHashSet();
            var theirs = receiver.Pairs!.Select(p => p.Key.Text()).Where(k => k is not null && k.StartsWith("chatchannel_")).ToHashSet();
            Assert.Equal(theirs, chat);
        }

        _out.WriteLine($"{files.Count} files written back, {Math.Max(0, pilots.Count - 1)} pilots kept under another's");
    }
}
