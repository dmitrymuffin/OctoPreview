using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OctoPreview.Localization;

namespace OctoPreview.Controls;

/// <summary>
/// The eyedropper: one click anywhere on the desktop, and the colour under the
/// pointer is the answer.
///
/// It reads a single pixel of the screen at the moment of the click, the way a
/// screenshot would. That includes the game's own window, which is the point -
/// the amber of an overview column is a better frame colour than any palette
/// guess - and it has nothing to do with the game's memory or its input.
/// </summary>
public sealed class ScreenPicker : Window
{
    private Color? _result;
    private readonly Border _plate = new();
    private readonly Border _swatch = new();
    private readonly TextBlock _hex = new();

    private ScreenPicker()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        AllowsTransparency = true;
        Cursor = Cursors.Cross;

        // Nearly clear: fully transparent would not take the click.
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        // A small plate that follows the pointer and says what it is over.
        var row = new StackPanel { Orientation = Orientation.Horizontal };

        _swatch.Width = 16;
        _swatch.Height = 16;
        _swatch.CornerRadius = new CornerRadius(3);
        _swatch.BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255));
        _swatch.BorderThickness = new Thickness(1);
        _swatch.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(_swatch);

        _hex.Foreground = Brushes.White;
        _hex.FontSize = 11;
        _hex.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(_hex);

        var hint = new TextBlock
        {
            Text = L.T("ColourDropperHint"),
            Foreground = new SolidColorBrush(Color.FromRgb(160, 166, 178)),
            FontSize = 10,
            Margin = new Thickness(0, 2, 0, 0),
        };

        var lines = new StackPanel();
        lines.Children.Add(row);
        lines.Children.Add(hint);

        _plate.Child = lines;
        _plate.Background = new SolidColorBrush(Color.FromArgb(230, 24, 26, 30));
        _plate.BorderBrush = new SolidColorBrush(Color.FromArgb(150, 120, 128, 140));
        _plate.BorderThickness = new Thickness(1);
        _plate.CornerRadius = new CornerRadius(4);
        _plate.Padding = new Thickness(8, 5, 8, 5);
        _plate.HorizontalAlignment = HorizontalAlignment.Left;
        _plate.VerticalAlignment = VerticalAlignment.Top;

        Content = new Canvas { Children = { _plate } };

        MouseMove += (_, e) => Follow(e.GetPosition(this));
        MouseLeftButtonUp += (_, e) => { _result = At(e.GetPosition(this)); Close(); };
        MouseRightButtonUp += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    /// <summary>Runs the picker. Null when the player backed out.</summary>
    public static Color? Pick()
    {
        var picker = new ScreenPicker();
        picker.ShowDialog();
        return picker._result;
    }

    private void Follow(Point p)
    {
        var colour = At(p);
        _swatch.Background = new SolidColorBrush(colour);
        _hex.Text = $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";

        // Below and to the right of the pointer, flipped when that would run off.
        var x = p.X + 18;
        var y = p.Y + 18;
        if (x + _plate.ActualWidth > ActualWidth) x = p.X - _plate.ActualWidth - 8;
        if (y + _plate.ActualHeight > ActualHeight) y = p.Y - _plate.ActualHeight - 8;
        Canvas.SetLeft(_plate, x);
        Canvas.SetTop(_plate, y);
    }

    /// <summary>The screen pixel under a point of this window, read as a screenshot would.</summary>
    private Color At(Point p)
    {
        var device = PointToScreen(p);

        try
        {
            using var bitmap = new System.Drawing.Bitmap(1, 1);
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
                g.CopyFromScreen((int)device.X, (int)device.Y, 0, 0, new System.Drawing.Size(1, 1));

            var px = bitmap.GetPixel(0, 0);
            return Color.FromRgb(px.R, px.G, px.B);
        }
        catch (System.Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return Colors.Gray;
        }
    }
}
