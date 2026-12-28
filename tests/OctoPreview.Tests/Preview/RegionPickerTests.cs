using System;
using System.Reflection;
using System.Windows;
using OctoPreview.Preview;
using Xunit;

namespace OctoPreview.Tests.Preview;

/// <summary>
/// Ending the crop overlay without taking the tool down with it.
///
/// The overlay cancels itself when it loses focus, and it says so by setting
/// DialogResult. That throws on a window which was not shown as a dialog, and
/// on one that is already closing - and both happen. The throw came out of a
/// WM_ACTIVATE handler, where nothing on the path can catch it, so it reached
/// the application handler, which logs it and after enough of them shuts the
/// tool down. What the player saw was crops that "break".
///
/// Everything here is built off screen; no overlay appears over anything.
/// </summary>
public sealed class RegionPickerTests
{
    /// <summary>A picker over a rectangle nobody can see, built the way the tool builds one.</summary>
    private static Window MakePicker(IntPtr client = default)
    {
        var pickerType = typeof(RegionPicker);
        var rectType = pickerType.Assembly.GetType("OctoPreview.Interop.RECT")!;

        var area = Activator.CreateInstance(rectType)!;
        rectType.GetField("Left")!.SetValue(area, -6000);
        rectType.GetField("Top")!.SetValue(area, -6000);
        rectType.GetField("Right")!.SetValue(area, -5600);
        rectType.GetField("Bottom")!.SetValue(area, -5700);

        var ctor = pickerType.GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
            null, new[] { rectType, typeof(string), typeof(IntPtr) }, null)!;

        return (Window)ctor.Invoke(new[] { area, "Test Pilot", (object)client });
    }

    private static void Cancel(Window picker) =>
        typeof(RegionPicker).GetMethod("Cancel", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(picker, new object?[] { "test" });

    [Fact]
    public void CancellingAPickerThatWasNotShownAsADialogDoesNotThrow()
    {
        Sta.Run(() =>
        {
            var picker = MakePicker();
            picker.Show();

            Cancel(picker);                            // the deactivation path, without a dialog

            Assert.Null(((RegionPicker)picker).Result);
        });
    }

    [Fact]
    public void CancellingTwiceDoesNotThrow()
    {
        Sta.Run(() =>
        {
            var picker = MakePicker();
            picker.Show();

            // A deactivation can arrive as part of the close the picker is
            // already doing, which is one cancel landing inside another.
            Cancel(picker);
            Cancel(picker);
        });
    }

    [Fact]
    public void ClosingItFromOutsideAndThenCancellingDoesNotThrow()
    {
        Sta.Run(() =>
        {
            var picker = MakePicker();
            picker.Show();
            picker.Close();

            Cancel(picker);
        });
    }
    /// <summary>
    /// A tester: "I select, the window closes after two seconds, I do not even
    /// move". The switch that brought the client forward landed it after the
    /// picker had opened, and the picker cancelled on losing the front. Early
    /// on, the client in front is taken back from, not given up to.
    /// </summary>
    [Fact]
    public void TheClientTurningUpInFrontEarlyIsTakenBackFrom()
    {
        Sta.Run(() =>
        {
            var client = new IntPtr(0x2E0E98);
            var picker = (RegionPicker)MakePicker(client);
            var t0 = new DateTime(2026, 10, 10, 12, 7, 51, DateTimeKind.Utc);
            picker.ReadyAt(t0);

            Assert.True(picker.Reclaim(client, t0.AddMilliseconds(250)));

            // Another window is the player leaving: that one cancels.
            Assert.False(picker.Reclaim(new IntPtr(0x1046A), t0.AddMilliseconds(300)));

            picker.Close();
        });
    }

    [Fact]
    public void LateOrOftenTheClientInFrontIsThePlayersDoing()
    {
        Sta.Run(() =>
        {
            var client = new IntPtr(0x2E0E98);
            var t0 = new DateTime(2026, 10, 10, 12, 7, 51, DateTimeKind.Utc);

            var late = (RegionPicker)MakePicker(client);
            late.ReadyAt(t0);
            Assert.False(late.Reclaim(client, t0.AddSeconds(5)));
            late.Close();

            var often = (RegionPicker)MakePicker(client);
            often.ReadyAt(t0);
            for (var i = 0; i < 3; i++) Assert.True(often.Reclaim(client, t0.AddMilliseconds(100 * (i + 1))));
            Assert.False(often.Reclaim(client, t0.AddMilliseconds(500)));
            often.Close();
        });
    }
}
