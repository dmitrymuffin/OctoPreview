using System.IO;
using OctoPreview.Logs;
using Xunit;

namespace OctoPreview.Tests.Logs;

/// <summary>
/// One path in the settings, two folders on disk.
///
/// EVE keeps Gamelogs and Chatlogs side by side under its logs folder, and all
/// three of those have been pasted into the box by someone. Refusing two of the
/// three would be pedantry, so any of them resolves to the pair.
/// </summary>
public sealed class LogFolderTests
{
    [Theory]
    [InlineData(@"D:\eve\logs")]
    [InlineData(@"D:\eve\logs\")]
    [InlineData(@"D:\eve\logs\Gamelogs")]
    [InlineData(@"D:\eve\logs\Gamelogs\")]
    [InlineData(@"D:\eve\logs\chatlogs")]
    [InlineData(@"D:\eve\logs\CHATLOGS")]
    [InlineData("\"D:\\eve\\logs\\Gamelogs\"")]   // Explorer's "Copy as path"
    [InlineData(" \"D:\\eve\\logs\" ")]
    public void AnyOfTheThreeFoldersResolvesToThePair(string typed)
    {
        var folders = LogFolders.Resolve(typed);

        Assert.Equal(@"D:\eve\logs", folders.Root);
        Assert.Equal(@"D:\eve\logs\Gamelogs", folders.Gamelogs);
        Assert.Equal(@"D:\eve\logs\Chatlogs", folders.Chatlogs);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NothingTypedMeansTheShellsDocumentsFolder(string? typed)
    {
        var folders = LogFolders.Resolve(typed);

        // The shell's Documents, not %USERPROFILE%\Documents built by hand:
        // Documents is very often redirected into OneDrive, and then the
        // hand-built path simply does not exist.
        Assert.EndsWith(Path.Combine("EVE", "logs"), folders.Root);
        Assert.Equal(folders.Gamelogs, GameLogWatcher.DefaultDirectory());
    }
}
