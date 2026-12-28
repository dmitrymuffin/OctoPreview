using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OctoPreview.Controls;

namespace OctoPreview.Tests;

/// <summary>
/// Driving a page of the window the way a hand does, with no window: finding
/// its controls, pressing them, and seeing what is on screen.
///
/// The pages are built in code, so there is no markup to query. Controls are
/// found on the logical tree - by type, by the automation id the page gave
/// them, or by the name a row carries.
/// </summary>
public static class Page
{
    /// <summary>Everything of one type under a root, however deep.</summary>
    public static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    /// <summary>A control of the page, by the id the page gave it.</summary>
    public static T ById<T>(DependencyObject page, string id) where T : DependencyObject =>
        All<T>(page).Single(e => AutomationProperties.GetAutomationId(e) == id);

    public static bool Has<T>(DependencyObject page, string id) where T : DependencyObject =>
        All<T>(page).Any(e => AutomationProperties.GetAutomationId(e) == id);

    /// <summary>Whether something is on screen: itself and everything it sits in.</summary>
    public static bool Shown(DependencyObject element)
    {
        for (var at = element; at is not null; at = LogicalTreeHelper.GetParent(at))
            if (at is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    /// <summary>Every piece of text on screen under a root, in tree order.</summary>
    public static IReadOnlyList<string> Texts(DependencyObject root) =>
        All<TextBlock>(root).Where(Shown).Select(t => t.Text).ToList();

    public static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    /// <summary>Presses a list row, found by the name it carries.</summary>
    public static void ClickRow(DependencyObject page, string name)
    {
        var row = All<Border>(page).First(b => AutomationProperties.GetName(b) == name);
        row.RaiseEvent(new MouseButtonEventArgs(InputManager.Current.PrimaryMouseDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent,
        });
    }

    /// <summary>
    /// The page as it looks in the window, for an eye to check: the window's own
    /// button and scroll-bar faces, drawn off screen into a PNG.
    /// </summary>
    public static void Picture(FrameworkElement panel, string path, int width = 1320, int height = 760)
    {
        var page = new Border { Background = Ui.PageFill, Padding = new Thickness(10), Child = panel, Width = width, Height = height };
        page.Resources.Add(typeof(Button), Ui.ButtonStyle());
        page.Resources.Add(typeof(ScrollBar), Ui.ScrollBarStyle());
        page.Resources.Add(typeof(ComboBox), Ui.ComboBoxStyle());
        page.Resources.Add(typeof(ComboBoxItem), Ui.ComboBoxItemStyle());
        page.Measure(new Size(width, height));
        page.Arrange(new Rect(0, 0, width, height));
        page.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(page);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);

        // Let go of the panel, so the same one can be pictured again after a click.
        page.Child = null;
    }

    /// <summary>
    /// Where a test should leave a picture of the page, if the run asked for one:
    /// the path in the named environment variable, or null on an ordinary run.
    /// </summary>
    public static string? PictureWanted(string variable)
    {
        var path = Environment.GetEnvironmentVariable(variable);
        return string.IsNullOrEmpty(path) ? null : path;
    }
}
