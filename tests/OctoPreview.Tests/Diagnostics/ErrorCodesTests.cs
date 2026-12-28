using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using OctoPreview.Diagnostics;
using Xunit;

namespace OctoPreview.Tests.Diagnostics;

/// <summary>Every logged error carries its code, in the form a search finds.</summary>
public sealed class ErrorCodesTests
{
    [Fact]
    public void AKnownCodeIsNamed()
    {
        Assert.Equal("0x80263001 DWM_E_COMPOSITIONDISABLED", ErrorCodes.Of(unchecked((int)0x80263001)));
        Assert.Equal("0x80070005 E_ACCESSDENIED", ErrorCodes.Of(new UnauthorizedAccessException()));
    }

    [Fact]
    public void AnUnknownOneIsStillItsHex()
    {
        Assert.Equal("0x8BADF00D", ErrorCodes.Of(unchecked((int)0x8BADF00D)));
    }

    [Fact]
    public void AWin32NumberIsGivenItsHresultForm()
    {
        Assert.Equal("0x80070005 E_ACCESSDENIED", ErrorCodes.OfWin32(5));
        Assert.Equal("0x80070578 INVALID_WINDOW_HANDLE", ErrorCodes.OfWin32(1400));
        Assert.Equal("0 OK", ErrorCodes.OfWin32(0));
    }

    [Fact]
    public void AWrappedExceptionGivesTheCodeOfWhatItWraps()
    {
        var inner = new COMException("composition off", unchecked((int)0x80263001));
        var wrapped = new System.Reflection.TargetInvocationException(inner);

        Assert.Equal("0x80263001 DWM_E_COMPOSITIONDISABLED", ErrorCodes.Of(wrapped));
    }
}
