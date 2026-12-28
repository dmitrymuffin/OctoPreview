using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// A method handed to the dispatcher by its bare name is called through
/// reflection with no arguments. If it has a parameter, even one with a default,
/// it fails with "Parameter count mismatch" at run time and the compiler never
/// says a word: "Close all clients" on the client settings tab fell over that
/// way (APP-02, 08.12). So every call goes as a lambda, and this test reads the
/// source for a bare name.
/// </summary>
public sealed class DispatcherCallsTests
{
    [Fact]
    public void TheDispatcherIsHandedLambdasNotBareMethodNames()
    {
        var src = Path.Combine(Root(), "src", "OctoPreview");
        var bare = new Regex(@"\b(BeginInvoke|InvokeAsync)\((DispatcherPriority\.\w+,\s*)?[A-Za-z_][\w.]*\)");
        var found = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) &&
                        !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (File: Path.GetFileName(f), Line: i + 1, Text: line.Trim())))
            .Where(l => !l.Text.StartsWith("//"))
            .Where(l => bare.IsMatch(l.Text))
            .Select(l => $"{l.File}:{l.Line}: {l.Text}")
            .ToArray();

        Assert.True(found.Length == 0, "Hand the dispatcher a lambda, () => Method():\n" + string.Join("\n", found));
    }

    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "docs")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("the repository root");
    }
}
