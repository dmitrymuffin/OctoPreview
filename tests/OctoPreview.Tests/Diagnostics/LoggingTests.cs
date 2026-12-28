using System.Linq;
using OctoPreview.Config;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// The logs say what changed and what went wrong without drowning: a save is
/// written as the fields it changed, secrets as changed and nothing more, and
/// a place that throws in a loop is written a few times and then counted.
/// </summary>
public sealed class LoggingTests
{
    [Fact]
    public void ASaveIsWrittenAsTheFieldsItChanged()
    {
        const string before = """{ "Preview": { "Opacity": 200, "Unlocked": false }, "Groups": [ { "Name": "Belts" } ] }""";
        const string after  = """{ "Preview": { "Opacity": 180, "Unlocked": false }, "Groups": [ { "Name": "Belts" }, { "Name": "Logi" } ] }""";

        var (lines, total) = ConfigDiff.Between(before, after);

        Assert.Equal(2, total);
        Assert.Contains("Preview.Opacity: 200 -> 180", lines);
        Assert.Contains("Groups[1].Name: (none) -> Logi", lines);
    }

    [Fact]
    public void ASecretIsWrittenAsChangedAndNeverAsItsValue()
    {
        const string before = """{ "Wanderer": { "ApiKey": "old-secret" }, "Discord": { "WebhookUrl": "https://a" } }""";
        const string after  = """{ "Wanderer": { "ApiKey": "new-secret" }, "Discord": { "WebhookUrl": "https://b" } }""";

        var (lines, _) = ConfigDiff.Between(before, after);

        Assert.Equal(2, lines.Count);
        Assert.All(lines, line => Assert.EndsWith("(secret, changed)", line));
        Assert.DoesNotContain(lines, line => line.Contains("secret\"") || line.Contains("old-secret") || line.Contains("new-secret") || line.Contains("https://"));
    }

    [Fact]
    public void NothingChangedIsNothingWritten()
    {
        const string same = """{ "A": 1, "B": [ 1, 2 ] }""";
        Assert.Equal(0, ConfigDiff.Between(same, same).Total);
    }

    [Fact]
    public void ALongListOfChangesIsCutButCounted()
    {
        var before = "{" + string.Join(",", Enumerable.Range(0, 60).Select(i => $"\"F{i}\": 0")) + "}";
        var after  = "{" + string.Join(",", Enumerable.Range(0, 60).Select(i => $"\"F{i}\": 1")) + "}";

        var (lines, total) = ConfigDiff.Between(before, after, limit: 40);

        Assert.Equal(60, total);
        Assert.Equal(40, lines.Count);
    }

    [Fact]
    public void APlaceThatThrowsInALoopIsWrittenAFewTimesThenCounted()
    {
        var written = Enumerable.Range(1, 2000).Where(ExceptionWatch.Worth).ToArray();
        Assert.Equal(new[] { 1, 2, 3, 10, 100, 1000 }, written);
    }
}
