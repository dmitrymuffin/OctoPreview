using OctoPreview;
using Xunit;

namespace OctoPreview.Tests.Config;

/// <summary>
/// A copy run against a settings file of its own keeps its logs beside that
/// file. Written into the player's folder, a test bench started while the
/// player's tool ran cut the player's dev.log short and replaced their boot.log.
/// </summary>
public sealed class StorageFolderTests
{
    private const string Home = @"C:\Users\Pilot\AppData\Roaming\OctoPreview";

    [Fact]
    public void ThePlayersFolderWhenNoOtherSettingsAreGiven()
    {
        Assert.Equal(Home, Storage.FolderFor(null, Home));
        Assert.Equal(Home, Storage.FolderFor("", Home));
    }

    [Fact]
    public void BesideTheSettingsFileWhenOneIsGiven()
    {
        Assert.Equal(@"D:\bench\run-1", Storage.FolderFor(@"D:\bench\run-1\config.json", Home));
    }
}
