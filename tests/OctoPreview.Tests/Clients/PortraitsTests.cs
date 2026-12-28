using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OctoPreview.Clients;
using OctoPreview.Controls;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// Pilots' faces from CCP's image server: asked for by id only, kept on disk,
/// not asked for at all with the switch off - and a face that never comes
/// leaves the initials.
/// </summary>
public sealed class PortraitsTests
{
    /// <summary>Answers like the image server would, and counts what it was asked.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public int Asked;
        public string? LastUrl;
        public string? LastAgent;
        public HttpStatusCode Answer = HttpStatusCode.OK;

        /// <summary>The version of the portrait the server has now.</summary>
        public string Tag = "\"v1\"";
        public string? AskedWithTag;
        public int BytesSent;

        /// <summary>How many of the first asks find no network.</summary>
        public int Unreachable;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (Interlocked.Increment(ref Asked) <= Unreachable) throw new HttpRequestException("no network");
            LastUrl = request.RequestUri!.ToString();
            LastAgent = request.Headers.UserAgent.ToString();
            AskedWithTag = request.Headers.IfNoneMatch.ToString();

            if (AskedWithTag == Tag) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));

            var response = new HttpResponseMessage(Answer);
            if (Answer == HttpStatusCode.OK)
            {
                var png = Png();
                BytesSent += png.Length;
                response.Content = new ByteArrayContent(png);
                response.Headers.ETag = System.Net.Http.Headers.EntityTagHeaderValue.Parse(Tag);
            }
            return Task.FromResult(response);
        }
    }

    private static byte[] Png()
    {
        var bitmap = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgr32, null, new byte[4 * 4 * 4], 16);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    [Fact]
    public void AFaceIsAskedForByIdOnceAndKeptOnDisk()
    {
        Sta.Run(() =>
        {
            using var dir = new TempFolder("octo-faces");
            var server = new FakeServer();
            var faces = new Portraits(dir.Path, name => name == "Alpha Pilot" ? 90000017 : null, () => true,
                                      Dispatcher.CurrentDispatcher, server);

            ImageSource? arrived = null;
            Assert.Null(faces.Want("Alpha Pilot", p => arrived = p));
            Pump(() => arrived is not null);

            Assert.NotNull(arrived);
            Assert.Equal(1, server.Asked);
            Assert.Equal("https://images.evetech.net/characters/90000017/portrait?size=64", server.LastUrl);
            Assert.Contains("OctoPreview", server.LastAgent);
            Assert.True(File.Exists(faces.FileOf(90000017)));

            // A second tool, a second start: the face is on disk, nothing is asked.
            var again = new Portraits(dir.Path, name => name == "Alpha Pilot" ? 90000017 : null, () => true,
                                      Dispatcher.CurrentDispatcher, server);
            Assert.NotNull(again.Want("Alpha Pilot", _ => { }));
            Assert.Equal(1, server.Asked);
        });
    }

    [Fact]
    public void OnceADayItOnlyAsksWhetherThePortraitChanged()
    {
        Sta.Run(() =>
        {
            using var dir = new TempFolder("octo-faces");
            var server = new FakeServer();
            Portraits Tool() => new(dir.Path, _ => 7, () => true, Dispatcher.CurrentDispatcher, server);

            ImageSource? first = null;
            Tool().Want("Alpha Pilot", p => first = p);
            Pump(() => first is not null);
            var sent = server.BytesSent;

            // A day later: asked with the version it has, answered "not changed", nothing downloaded.
            var file = Tool().FileOf(7);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-2));
            var renewed = false;
            var later = Tool();
            later.Renewed += () => renewed = true;
            Assert.NotNull(later.Want("Alpha Pilot", _ => { }));        // shown at once from the disk
            Pump(() => server.Asked == 2);
            Pump(() => false, TimeSpan.FromMilliseconds(150));

            Assert.Equal("\"v1\"", server.AskedWithTag);
            Assert.Equal(sent, server.BytesSent);
            Assert.True(DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromMinutes(1));
            Assert.False(renewed);

            // The pilot changed their portrait: downloaded again, and the lists are told.
            server.Tag = "\"v2\"";
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-2));
            var changed = Tool();
            changed.Renewed += () => renewed = true;
            changed.Want("Alpha Pilot", _ => { });
            Pump(() => renewed);

            Assert.True(renewed);
            Assert.True(server.BytesSent > sent);
            Assert.Equal("\"v2\"", File.ReadAllText(Tool().TagOf(7)));
        });
    }

    [Fact]
    public void WithTheSwitchOffOrNoIdNothingIsAsked()
    {
        Sta.Run(() =>
        {
            using var dir = new TempFolder("octo-faces");
            var server = new FakeServer();
            var off = new Portraits(dir.Path, _ => 1, () => false, Dispatcher.CurrentDispatcher, server);
            Assert.Null(off.Want("Alpha Pilot", _ => { }));

            var unknown = new Portraits(dir.Path, _ => null, () => true, Dispatcher.CurrentDispatcher, server);
            Assert.Null(unknown.Want("Nobody", _ => { }));

            Pump(() => false, TimeSpan.FromMilliseconds(200));
            Assert.Equal(0, server.Asked);
        });
    }

    [Fact]
    public void AFaceThatNeverComesLeavesTheInitials()
    {
        Sta.Run(() =>
        {
            using var dir = new TempFolder("octo-faces");
            var server = new FakeServer { Answer = HttpStatusCode.NotFound };
            var faces = new Portraits(dir.Path, _ => 42, () => true, Dispatcher.CurrentDispatcher, server);

            var called = false;
            Assert.Null(faces.Want("Alpha Pilot", _ => called = true));
            Pump(() => server.Asked > 0, TimeSpan.FromSeconds(2));
            Pump(() => false, TimeSpan.FromMilliseconds(200));

            Assert.False(called);
            Assert.False(File.Exists(faces.FileOf(42)));
        });
    }

    [Fact]
    public void AFaceAskedForWithoutANetworkIsAskedForAgainUntilItComes()
    {
        Sta.Run(() =>
        {
            using var dir = new TempFolder("octo-faces");
            var server = new FakeServer { Unreachable = 2 };
            var faces = new Portraits(dir.Path, _ => 42, () => true, Dispatcher.CurrentDispatcher, server)
            {
                RetryAfter = TimeSpan.FromMilliseconds(30),
            };

            ImageSource? arrived = null;
            Assert.Null(faces.Want("Alpha Pilot", p => arrived = p));
            Pump(() => arrived is not null);

            Assert.NotNull(arrived);              // the third try, once the network is up
            Assert.Equal(3, server.Asked);
        });
    }

    [Fact]
    public void AFaceTheServerDoesNotHaveIsNotAskedForAgain()
    {
        Sta.Run(() =>
        {
            using var dir = new TempFolder("octo-faces");
            var server = new FakeServer { Answer = HttpStatusCode.NotFound };
            var faces = new Portraits(dir.Path, _ => 42, () => true, Dispatcher.CurrentDispatcher, server)
            {
                RetryAfter = TimeSpan.FromMilliseconds(30),
            };

            faces.Want("Alpha Pilot", _ => { });
            Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.Equal(1, server.Asked);
        });
    }

    [Fact]
    public void ARememberedIdGivesTheFaceWithoutTheLogsAndTheLogsWin()
    {
        using var dir = new TempFolder("octo-ids");
        var game = Path.Combine(dir.Path, "Gamelogs");
        var nowhere = Path.Combine(dir.Path, "Chatlogs");

        // No logs at all: the id kept in the config is the one.
        var ids = new PilotIds(() => (game, nowhere), new System.Collections.Generic.Dictionary<string, long> { ["Alpha Pilot"] = 42 });
        Assert.Equal(42, ids.Of("alpha pilot"));

        // The logs say otherwise: they win, and the new id is there to be kept.
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "20261115_101010_90000017.txt"),
            "------------------------------------------------------------\r\n  Gamelog\r\n  Listener: Alpha Pilot\r\n");
        var learnt = new ManualResetEventSlim();
        ids.Learnt += learnt.Set;
        ids.Read();
        Assert.True(learnt.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(90000017, ids.Of("Alpha Pilot"));
        Assert.Equal(90000017, ids.Known["ALPHA PILOT"]);
    }

    [Theory]
    [InlineData("Alpha Pilot", "AP")]
    [InlineData("fake pilot 22", "FP")]
    [InlineData("Octopus", "OC")]
    [InlineData("Third Fake Pilot", "TF")]
    [InlineData("", "?")]
    public void InitialsReadLikeAName(string name, string initials) => Assert.Equal(initials, Ui.Initials(name));

    private static void Pump(Func<bool> done, TimeSpan? limit = null)
    {
        var until = DateTime.UtcNow + (limit ?? TimeSpan.FromSeconds(5));
        while (!done() && DateTime.UtcNow < until)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }
}
