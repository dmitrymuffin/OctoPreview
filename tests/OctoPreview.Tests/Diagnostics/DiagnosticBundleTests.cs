using System.IO;
using System.IO.Compression;
using System.Linq;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// One button, one file, and the file has to be openable while the tool that
/// wrote it is still writing to the logs inside it.
/// </summary>
public sealed class DiagnosticBundleTests
{
    [Fact]
    public void TheBundleIsAZipWithTheSystemReportInIt()
    {
        using var dir = new TempFolder("octo-bundle");

        var path = DiagnosticBundle.Write(dir.Path);

        Assert.True(File.Exists(path));
        Assert.EndsWith(".zip", path);

        using var zip = ZipFile.OpenRead(path);
        var names = zip.Entries.Select(e => e.Name).ToList();

        // The report is composed by the button itself, so it is always there
        // even on a machine that has never run the app.
        Assert.Contains("system.log", names);

        // And what is inside it is the report, not an empty file.
        using var reader = new StreamReader(zip.GetEntry("system.log")!.Open());
        Assert.Contains("screens", reader.ReadToEnd());
    }
}
