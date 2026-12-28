using OctoPreview.Clients;
using OctoPreview.Config;
using Xunit;

namespace OctoPreview.Tests.Clients;

/// <summary>
/// A game process opens windows of its own that are not a client - a tester
/// saw "UIHubMouseHiderWindow" in the pilot list. Only "EVE - Name" is a
/// logged-in client, and a name remembered from such a window is dropped.
/// </summary>
public sealed class HelperWindowTests
{
    [Theory]
    [InlineData("EVE - Fake Pilot 24", true)]
    [InlineData("EVE - Фейк Пилот 14", true)]
    [InlineData("UIHubMouseHiderWindow", false)]
    [InlineData("EVE - ", false)]
    [InlineData("Some Window", false)]
    public void OnlyEveDashNameIsALoggedInClient(string title, bool client) =>
        Assert.Equal(client, WindowEnumerator.IsClientTitle(title));

    [Fact]
    public void ANameRememberedFromAHelperWindowIsDroppedOnLoad()
    {
        using var folder = new TempFolder("octo-helper");
        var path = System.IO.Path.Combine(folder.Path, "config.json");
        var config = new AppConfig();
        config.KnownCharacters.AddRange(new[] { "Onixath", "UIHubMouseHiderWindow", "zzz7-11", "DarkWindow" });
        config.Save(path);

        var loaded = AppConfig.Load(path);
        Assert.Equal(new[] { "Onixath", "zzz7-11", "DarkWindow" }, loaded.KnownCharacters);
    }
}
