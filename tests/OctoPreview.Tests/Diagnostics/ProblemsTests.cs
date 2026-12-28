using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// The beta's rule: wherever something can fail, it fails with a code. The
/// codes are unique, in one form, and every one is written up in
/// docs/diagnostics.md - so a code in a report is always one place in the code
/// and one line in the docs.
/// </summary>
public sealed class ProblemsTests
{
    [Fact]
    public void EveryCodeIsUniqueAndInOneForm()
    {
        Assert.NotEmpty(Problems.All);
        Assert.All(Problems.All, p => Assert.Matches(@"^[A-Z]{3}-\d{2}$", p.Code));
        Assert.Equal(Problems.All.Count, Problems.All.Select(p => p.Code).Distinct().Count());
        Assert.All(Problems.All, p => Assert.False(string.IsNullOrWhiteSpace(p.What)));
    }

    [Fact]
    public void EveryCodeIsWrittenUpInTheDocs()
    {
        var docs = File.ReadAllText(Path.Combine(Root(), "docs", "diagnostics.md"));
        var listed = Regex.Matches(docs, @"^\| ([A-Z]{3}-\d{2}) \|", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToHashSet();

        Assert.Empty(Problems.All.Select(p => p.Code).Where(code => !listed.Contains(code)));
        Assert.Empty(listed.Where(code => Problems.All.All(p => p.Code != code)));   // nothing documented that the code lacks
    }

    [Fact]
    public void ThePlayerSeesTheCodeBesideTheWords()
    {
        Assert.Contains("IMP-02", Problems.ImportUnreadable.Tell("Couldn't read"));
        Assert.StartsWith("Couldn't read", Problems.ImportUnreadable.Tell("Couldn't read"));
    }

    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "docs")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("the repository root");
    }
}
