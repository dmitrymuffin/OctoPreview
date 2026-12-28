using System;
using System.Globalization;
using System.Linq;
using System.Windows.Controls;
using OctoPreview.Controls;
using OctoPreview.Localization;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// Numbers going into the kit and coming out of it (found reading the tool
/// for defects, 13.12): a comma typed as a decimal mark was read as a
/// thousands separator, and a figure just under a unit's boundary was shown
/// in the unit below with a thousand of it.
/// </summary>
public sealed class KitNumbersTests
{
    private static TextBox FieldOf(System.Windows.UIElement box) =>
        box as TextBox ?? ((Panel)box).Children.OfType<TextBox>().First();

    [Theory]
    [InlineData("1,5", 1.5)]
    [InlineData("0,5", 0.5)]
    [InlineData("1.5", 1.5)]
    [InlineData(" 12 ", 12)]
    public void ACommaIsADecimalMark(string typed, double expected)
    {
        Sta.Run(() =>
        {
            double? got = null;
            var field = FieldOf(Ui.NumberBox(3, v => got = v, "s"));
            field.Text = typed;
            Assert.Equal(expected, got);
        });
    }

    [Theory]
    [InlineData("1,5,")]
    [InlineData("abc")]
    [InlineData("NaN")]
    public void WhatIsNotANumberCommitsNothing(string typed)
    {
        Sta.Run(() =>
        {
            double? got = null;
            var field = FieldOf(Ui.NumberBox(3, v => got = v, ""));
            field.Text = typed;
            Assert.Null(got);
        });
    }

    [Fact]
    public void AFigureIsShownInTheUnitItRoundsInto()
    {
        var million = L.T("UnitMillion");
        var thousand = L.T("UnitThousand");
        var billion = L.T("UnitBillion");

        Assert.EndsWith(thousand, Ui.Short(999_400));
        Assert.Equal(1.00.ToString("0.00", CultureInfo.CurrentCulture) + " " + million, Ui.Short(999_700));
        Assert.Equal(10.0.ToString("0.0", CultureInfo.CurrentCulture) + " " + million, Ui.Short(9_996_000));
        Assert.Equal(1.00.ToString("0.00", CultureInfo.CurrentCulture) + " " + billion, Ui.Short(999_960_000));
    }

    [Fact]
    public void AStretchIsNeverSixtyOfTheSmallerUnit()
    {
        Assert.Equal(L.T("LengthMinutes", 59), Ui.Length(new TimeSpan(0, 59, 40)));
        Assert.Equal(L.T("LengthSeconds", 59), Ui.Length(TimeSpan.FromSeconds(59.6)));
    }
}
