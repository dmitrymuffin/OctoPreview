using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Clients;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// Noticing that a client has lost the server.
///
/// The log says so eventually - over a year of one player's gamelogs, "the
/// connection to the server was closed" landed between one and twenty-six
/// minutes after the drop at downtime - and meanwhile the window is not hung,
/// not hidden and still titled with the pilot's name. So the socket is asked
/// instead, and the log becomes the confirmation rather than the alarm.
///
/// Two rules keep it from crying wolf. A client whose game connection was
/// never seen is never called disconnected, because a client told to use 443
/// is indistinguishable from the ordinary web connections every client keeps.
/// And a single empty look is not a disconnect, because a jump closes the
/// socket for a moment.
/// </summary>
public sealed class ConnectionTests
{
    private static WindowInfo Window(int handle, string character) => new()
    {
        Handle = new IntPtr(handle),
        ProcessId = (uint)handle,
        StartedAt = new DateTime(2026, 9, 12, 16, 0, handle, DateTimeKind.Local),
        Title = "EVE - " + character,
        Character = character,
    };

    private sealed class Fleet
    {
        public readonly ClientTracker Tracker;
        public HashSet<uint> Online = new();

        public Fleet(AppConfig config, params string[] pilots)
        {
            var windows = pilots.Select((p, i) => Window(i + 1, p)).ToList();
            Online = windows.Select(w => w.ProcessId).ToHashSet();

            Tracker = new ClientTracker(config)
            {
                Source = () => windows,
                HealthSource = _ => ClientHealth.Ok,
                ConnectionSource = () => Online,
            };
        }

        public EveClient this[string pilot] =>
            Tracker.Clients.Single(c => c.EffectiveCharacter == pilot);

        public void Tick(int times = 1)
        {
            for (var i = 0; i < times; i++) Tracker.Refresh();
        }
    }

    [Fact]
    public void AConnectedClientIsNotDropped()
    {
        using var dir = new TempFolder("octo-conn");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A");

        fleet.Tick();

        Assert.True(fleet["A"].GameConnected);
        Assert.True(fleet["A"].EverConnected);
        Assert.False(fleet["A"].Dropped);
    }

    [Fact]
    public void LosingTheSocketForLongEnoughIsADisconnect()
    {
        using var dir = new TempFolder("octo-conn");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A");
        fleet.Tick();

        fleet.Online.Clear();

        // A gate jump or a wormhole roll closes the socket for a few seconds, so
        // short of the threshold is not a disconnect.
        fleet.Tick(EveClient.DropMisses - 1);
        Assert.False(fleet["A"].Dropped);

        fleet.Tick();
        Assert.True(fleet["A"].Dropped);
        Assert.True(fleet["A"].LostConnection);
    }

    [Fact]
    public void ComingBackClearsItAndTheLogLineWithIt()
    {
        using var dir = new TempFolder("octo-conn");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A");
        fleet.Tick();

        fleet.Online.Clear();
        fleet.Tick(EveClient.DropMisses);
        Assert.True(fleet["A"].Dropped);

        // The gamelog line usually arrives while the client is still down, and
        // it must not outlive the reconnect.
        fleet["A"].DisconnectedAt = DateTime.Now;

        fleet.Online.Add(1);
        fleet.Tick();

        Assert.False(fleet["A"].Dropped);
        Assert.Null(fleet["A"].DisconnectedAt);
        Assert.Equal(0, fleet["A"].ConnectionMisses);
    }

    [Fact]
    public void AClientWhoseConnectionWasNeverSeenIsNeverCalledDisconnected()
    {
        using var dir = new TempFolder("octo-conn");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A");
        fleet.Online.Clear();               // as if it were reaching the server over 443

        fleet.Tick(10);

        Assert.False(fleet["A"].EverConnected);
        Assert.False(fleet["A"].Dropped);
        Assert.Equal(0, fleet["A"].ConnectionMisses);
    }

    [Fact]
    public void OneClientDroppingDoesNotDropTheOthers()
    {
        using var dir = new TempFolder("octo-conn");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A", "B");
        fleet.Tick();

        fleet.Online.Remove(1);
        fleet.Tick(EveClient.DropMisses);

        Assert.True(fleet["A"].Dropped);
        Assert.False(fleet["B"].Dropped);
    }

    [Fact]
    public void TheLogAloneStillCountsAsADisconnect()
    {
        using var dir = new TempFolder("octo-conn");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A");
        fleet.Online.Clear();
        fleet.Tick();

        // Nothing was ever seen on the socket, so the socket says nothing - but
        // the gamelog can still speak, the way it did before any of this.
        fleet["A"].DisconnectedAt = DateTime.Now;
        Assert.True(fleet["A"].Dropped);
    }

    [Fact]
    public void TheDropAndTheReturnAreAnnouncedOnceEach()
    {
        using var dir = new TempFolder("octo-conn");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A");

        var lost = new List<string>();
        var back = new List<string>();
        fleet.Tracker.ConnectionLost += c => lost.Add(c.EffectiveCharacter);
        fleet.Tracker.ConnectionRestored += c => back.Add(c.EffectiveCharacter);

        fleet.Tick();
        Assert.Empty(lost);

        fleet.Online.Clear();
        fleet.Tick(EveClient.DropMisses + 1);

        // Once when it crosses, not once per refresh for as long as it is down.
        Assert.Equal(new[] { "A" }, lost);
        Assert.Empty(back);

        fleet.Online.Add(1);
        fleet.Tick(3);

        Assert.Equal(new[] { "A" }, back);
        Assert.Single(lost);
    }

    [Fact]
    public void GoingDownAndComingBackTwiceIsAnnouncedTwice()
    {
        using var dir = new TempFolder("octo-conn");
        var fleet = new Fleet(AppConfig.Load(dir.File("config.json")), "A");

        var lost = 0;
        fleet.Tracker.ConnectionLost += _ => lost++;

        fleet.Tick();
        for (var round = 0; round < 2; round++)
        {
            fleet.Online.Clear();
            fleet.Tick(EveClient.DropMisses);
            fleet.Online.Add(1);
            fleet.Tick(1);
        }

        Assert.Equal(2, lost);
    }

    [Fact]
    public void ARealConnectionOnTheGamePortIsFound()
    {
        // The part of this that can quietly be wrong is the parsing: the port
        // arrives byte-swapped inside a 32-bit field, and a row is read by
        // stride out of an unmanaged table. So a real connection is made on
        // the game port, over the loopback, and has to be found.
        using var listener = new System.Net.Sockets.TcpListener(
            System.Net.IPAddress.Loopback, 26000);

        try { listener.Start(); }
        catch (System.Net.Sockets.SocketException)
        {
            // Something else holds the port - an actual client, most likely.
            return;
        }

        using var client = new System.Net.Sockets.TcpClient();
        client.Connect(System.Net.IPAddress.Loopback, 26000);
        using var accepted = listener.AcceptTcpClient();

        var mine = (uint)Environment.ProcessId;

        // The table can lag the handshake by a moment.
        var found = false;
        for (var i = 0; i < 20 && !found; i++)
        {
            found = GameConnection.Connected().Contains(mine);
            if (!found) System.Threading.Thread.Sleep(50);
        }

        Assert.True(found, "an established connection to port 26000 was not found");
    }

    [Fact]
    public void AskingTheRealMachineDoesNotThrowAndAnswersQuickly()
    {
        // Not "there is a client running": there may not be. Only that the
        // question is safe to ask on a tick, which is what it costs.
        var started = DateTime.UtcNow;
        var connected = GameConnection.Connected();
        var took = DateTime.UtcNow - started;

        Assert.NotNull(connected);
        Assert.True(took < TimeSpan.FromSeconds(1), $"took {took.TotalMilliseconds:F0} ms");
    }
}
