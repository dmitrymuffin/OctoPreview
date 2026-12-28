using System;
using System.IO;
using System.Runtime.InteropServices;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>
/// The one fault the process hands over on rather than swallows. A tester's
/// errors.log with forty identical UCEERR_RENDERTHREADFAILURE entries in as
/// many seconds is what it looks like when this is missed.
/// </summary>
public sealed class RenderFailureTests
{
    [Fact]
    public void TheRenderThreadDyingIsRecognisedByItsHResult()
    {
        var ex = new COMException("UCEERR_RENDERTHREADFAILURE", RenderFailure.UceerrRenderThreadFailure);
        Assert.True(RenderFailure.Is(ex));
    }

    [Fact]
    public void ItIsFoundWhenWrapped()
    {
        var inner = new COMException("UCEERR_RENDERTHREADFAILURE", RenderFailure.UceerrRenderThreadFailure);
        Assert.True(RenderFailure.Is(new InvalidOperationException("layout", inner)));
    }

    [Fact]
    public void OtherFaultsAreNotIt()
    {
        Assert.False(RenderFailure.Is(new IOException("disk")));
        Assert.False(RenderFailure.Is(new COMException("something else", unchecked((int)0x80004005))));
        Assert.False(RenderFailure.Is(null));
    }
}
