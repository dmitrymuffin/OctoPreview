using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// The config hands out the active profile's collections under its own name -
/// Placements, BlankPlacements, CompactPlacements and the rest - so the rest of
/// the tool never has to ask which profile is in force.
///
/// Every one of those shortcuts has to be kept out of the file. One was written
/// without the attribute and the tool then saved an empty CompactPlacements at
/// the top level as well as inside the profile: harmless that day, and exactly
/// the shape of a bug that returns as "why are my places in two places".
/// </summary>
public sealed class ShortcutsTests
{
    [Fact]
    public void AShortcutToTheActiveProfileIsNeverWrittenToTheFile()
    {
        var shortcuts = typeof(AppConfig)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && !p.CanWrite)
            .Where(p => p.GetMethod?.GetCustomAttribute<CompilerGeneratedAttribute>() is null)
            .ToList();

        // Not vacuously: a filter that stopped finding the shortcuts would make
        // this test pass by examining nothing.
        Assert.True(shortcuts.Count >= 6, $"found only {shortcuts.Count} shortcuts to check");

        var written = shortcuts
            .Where(p => p.GetCustomAttribute<JsonIgnoreAttribute>() is null)
            .Select(p => p.Name)
            .ToList();

        Assert.Empty(written);
    }
}
