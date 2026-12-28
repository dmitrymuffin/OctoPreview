using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OctoPreview.Controls;

/// <summary>
/// Finding the list row under a point.
///
/// One implementation on purpose. Hit testing a list does not necessarily hand back
/// something on the visual tree: a TextBlock built out of Run inlines - which is how
/// a matched word gets highlighted - answers with the Run, and a Run is a
/// ContentElement. VisualTreeHelper.GetParent throws on one rather than returning
/// null, so a walk that assumes visuals turns every press over a line of text into
/// an exception.
/// </summary>
public static class TreeWalk
{
    /// <summary>The row under the point, or null.</summary>
    public static ListBoxItem? RowAt(ListBox list, Point point)
    {
        var hit = list.InputHitTest(point) as DependencyObject;

        while (hit is not null and not ListBoxItem) hit = ParentOf(hit);

        return hit as ListBoxItem;
    }

    /// <summary>Up one level, whichever tree the node happens to live in.</summary>
    public static DependencyObject? ParentOf(DependencyObject node) => node switch
    {
        Visual or System.Windows.Media.Media3D.Visual3D => VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node),
        FrameworkContentElement content => content.Parent,
        ContentElement element => ContentOperations.GetParent(element),
        _ => LogicalTreeHelper.GetParent(node),
    };

    /// <summary>
    /// Whether the thing an event came from sits inside something of this kind:
    /// a tick inside a card is not a click on the card, and a key field inside a
    /// row is not a click on the row.
    /// </summary>
    public static bool Within<T>(object? source) where T : DependencyObject
    {
        for (var node = source as DependencyObject; node is not null; node = ParentOf(node))
            if (node is T) return true;
        return false;
    }
}
