using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// A refused SwitchToThisWindow reddens the taskbar button, landed or not in the
/// end (owner's pink taskbar, 10.12). There is one place that makes the call,
/// and everyone who goes through it takes the flash off within a few lines.
/// Read from the source: the flash itself needs a real taskbar and the front.
/// </summary>
public sealed class TaskbarFlashTests
{
    [Fact]
    public void EveryShellSwitchIsFollowedByTakingTheFlashOff()
    {
        var src = Path.Combine(Root(), "src", "OctoPreview");
        var callers = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Sum(f => Regex.Matches(File.ReadAllText(f), @"NativeMethods\.SwitchToThisWindow\(").Count);
        Assert.Equal(1, callers);

        var lines = File.ReadAllLines(Path.Combine(src, "Clients", "WindowSwitcher.cs"));
        var asks = Enumerable.Range(0, lines.Length).Where(i => Regex.IsMatch(lines[i], @"^\s+AskShell\(\w+\);")).ToArray();
        Assert.NotEmpty(asks);
        foreach (var at in asks)
            Assert.True(lines.Skip(at + 1).Take(15).Any(l => Regex.IsMatch(l, @"^\s+StopFlash(Soon)?\(")),
                $"WindowSwitcher.cs:{at + 1} asks the shell and leaves the flash on");
    }

    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "docs")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("the repository root");
    }
}
