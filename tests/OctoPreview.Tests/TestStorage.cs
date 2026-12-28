using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace OctoPreview.Tests;

internal static class TestStorage
{
    [ModuleInitializer]
    internal static void IsolateSettings()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"octopreview-tests-{Guid.NewGuid():N}");
        Environment.SetEnvironmentVariable("OCTOPREVIEW_CONFIG", Path.Combine(folder, "config.json"));
    }
}
