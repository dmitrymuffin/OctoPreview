using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// Getting the settings onto disk without losing them.
///
/// Three things had to be true and only one of them was. A write must not be
/// done on every notch of a slider. It must never leave a half-written file
/// where an evening of arranging previews used to be. And it must survive
/// somebody else holding the file for a moment - an antivirus, a sync agent,
/// a second copy of the tool - which happened during testing and cost a save.
/// </summary>
public sealed class SaveTests
{
    [Fact]
    public void ABurstOfChangesBecomesOneWrite()
    {
        using var dir = new TempFolder("octo-save");
        var path = dir.File("config.json");

        // A slider being dragged: a hundred changes, each of which used to be a
        // full serialisation and a full file write.
        for (var i = 1; i <= 100; i++) ConfigWriter.Queue(path, "{\"Scale\":" + i + "}");

        Assert.False(File.Exists(path));               // nothing on disk yet

        ConfigWriter.Flush();

        // One write, carrying the last value rather than some value in the middle.
        Assert.Equal("{\"Scale\":100}", File.ReadAllText(path));
    }

    [Fact]
    public void AnOlderSnapshotNeverLandsOverANewerOne()
    {
        using var dir = new TempFolder("octo-save");
        var path = dir.File("config.json");

        // The deferred write and a flush can race for the disk, each holding a
        // snapshot of its own moment. Whichever gets there second must not win
        // if it is the older of the two - that is how a reset came to "do nothing".
        ConfigWriter.Write(path, "{\"Scale\":2}", serial: 2);
        ConfigWriter.Write(path, "{\"Scale\":1}", serial: 1);
        Assert.Equal("{\"Scale\":2}", File.ReadAllText(path));

        ConfigWriter.Write(path, "{\"Scale\":3}", serial: 3);
        Assert.Equal("{\"Scale\":3}", File.ReadAllText(path));
    }

    [Fact]
    public void TheDeferredWriteHappensOnItsOwn()
    {
        using var dir = new TempFolder("octo-save");
        var path = dir.File("config.json");

        ConfigWriter.Queue(path, "{\"Opacity\":111}");

        // Nobody has to ask again: the write lands by itself shortly after.
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!File.Exists(path) && DateTime.UtcNow < deadline) Thread.Sleep(25);

        Assert.True(File.Exists(path));
        Assert.Equal("{\"Opacity\":111}", File.ReadAllText(path));
    }

    [Fact]
    public void ChangingTheSettingsLeavesTheFileAloneUntilItIsFlushed()
    {
        using var dir = new TempFolder("octo-save");
        var path = dir.File("config.json");

        var c = AppConfig.Load(path);
        c.Preview.Scale = 77;
        c.Save(path);

        var written = File.GetLastWriteTimeUtc(path);
        var text = File.ReadAllText(path);

        c.Preview.Scale = 78;
        c.TrySave();

        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
        Assert.Equal(text, File.ReadAllText(path));

        AppConfig.FlushSaves();
        Assert.Equal(78, AppConfig.Load(path).Preview.Scale);
    }

    [Fact]
    public void SaveLeavesNoTemporaryFileBehind()
    {
        using var dir = new TempFolder("octo-save");
        var path = dir.File("config.json");

        AppConfig.Load(path).Save(path);

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void AFileSomebodyElseIsHoldingIsWrittenOnceTheyLetGo()
    {
        using var dir = new TempFolder("octo-save");
        var path = dir.File("config.json");

        var c = AppConfig.Load(path);
        c.Preview.Scale = 42;
        c.Save(path);

        // Somebody has it open for a moment: a scanner reading it, a sync agent
        // uploading it, a second copy of the tool writing its own settings.
        var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var released = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            Thread.Sleep(200);
            holder.Dispose();
            released.Set();
        });
        thread.Start();

        c.Preview.Scale = 43;
        c.Save(path);

        Assert.True(released.Wait(TimeSpan.FromSeconds(5)));
        thread.Join();

        Assert.Equal(43, AppConfig.Load(path).Preview.Scale);
    }

    [Fact]
    public void TheFileIsNeverSeenHalfWritten()
    {
        using var dir = new TempFolder("octo-save");
        var path = dir.File("config.json");

        var c = AppConfig.Load(path);
        for (var i = 0; i < 40; i++)
        {
            c.Preview.Scale = 20 + i;
            c.Save(path);

            // Read back on every pass. A truncate-then-fill write can be caught
            // empty here; a write staged and moved cannot.
            var text = File.ReadAllText(path);
            Assert.NotEmpty(text);

            using var parsed = JsonDocument.Parse(text);
            Assert.Equal(20 + i, parsed.RootElement.GetProperty("Preview").GetProperty("Scale").GetInt32());
        }
    }
}
