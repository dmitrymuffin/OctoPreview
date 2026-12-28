using System;
using System.Diagnostics;
using System.IO;
using OctoPreview;
using OctoPreview.Interop;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// A tester unzipped a new build and started it while build 56 was still
/// running: the old window came forward, and they went on testing 56. A second
/// copy now reads the running one's build from its exe and says so. These pin
/// the two reads that takes.
/// </summary>
public sealed class RunningBuildTests
{
    [Fact]
    public void TheExeOfAProcessIsFoundByItsId()
    {
        var path = NativeMethods.ImagePathOf((uint)Environment.ProcessId);

        Assert.NotNull(path);
        Assert.Equal(Process.GetCurrentProcess().MainModule!.FileName, path, ignoreCase: true);
    }

    [Fact]
    public void TheBuildWrittenInTheFileIsTheOneTheToolCallsItself()
    {
        var file = FileVersionInfo.GetVersionInfo(typeof(Branding).Assembly.Location).ProductVersion ?? "";
        var plus = file.IndexOf('+');

        Assert.Equal(Branding.Version, plus < 0 ? file : file[..plus]);
        Assert.Contains("build ", Branding.Version);
    }

    [Fact]
    public void ThereIsNothingToSayWhenNoOtherCopyRuns()
    {
        // The test host is not OctoPreview, so no process shares its name with it
        // here but itself - and itself is never counted.
        Assert.Null(SingleInstance.RunningVersion());
    }
}
