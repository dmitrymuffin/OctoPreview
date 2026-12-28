using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// No hover hints anywhere (owner, 30.10 and again 16.11): they are to be
/// written again in a place of their own. They came back once with new code, so
/// this test reads the source and fails on any ToolTip. The tray icon's balloon
/// is Windows' own and stays.
/// </summary>
public sealed class NoHoverHintsTests
{
    [Fact]
    public void NoControlHasAHoverHint()
    {
        var src = Path.Combine(Root(), "src", "OctoPreview");
        var found = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) &&
                        !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (File: Path.GetFileName(f), Line: i + 1, Text: line.Trim())))
            .Where(l => !l.Text.StartsWith("//") && !l.Text.StartsWith("///"))
            .Where(l => Regex.IsMatch(l.Text, @"\bToolTip(Service)?\b") && !l.Text.Contains("ToolTipIcon"))
            .Select(l => $"{l.File}:{l.Line}: {l.Text}")
            .ToArray();

        Assert.True(found.Length == 0, "Hover hints are not wanted:\n" + string.Join("\n", found));
    }

    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "docs")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("the repository root");
    }
}
