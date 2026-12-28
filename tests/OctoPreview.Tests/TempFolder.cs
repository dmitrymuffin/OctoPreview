using System;
using System.IO;

namespace OctoPreview.Tests;

/// <summary>A throwaway directory that deletes itself when the test is done.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; }

    public TempFolder(string prefix)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            prefix + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path);
    }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        // A file the test left open, or an antivirus still looking at one, must
        // not turn a passing test into a failing run.
        try { Directory.Delete(Path, recursive: true); } catch { }
    }
}
