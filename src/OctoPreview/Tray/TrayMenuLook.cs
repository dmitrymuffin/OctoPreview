using System.Drawing;
using System.Windows.Forms;
using OctoPreview.Controls;

namespace OctoPreview.Tray;

/// <summary>
/// The tray menu in the window's own look: the dark of a popup, light words,
/// a soft lift under the pointer, the accent on the profile in force, the
/// window's font, and Windows 11's round corners.
///
/// WinForms draws a menu in the light grey of the nineties unless told
/// otherwise, and the tray menu is the one piece of the tool that is
/// WinForms - it stood out as somebody else's program. Only the look is
/// changed here; the items are TrayIcon's.
/// </summary>
internal static class TrayMenuLook
{
    private static Color From(System.Windows.Media.Color c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    private static readonly Color Fill = Color.FromArgb(32, 35, 41);      // Ui.PopupFill
    private static readonly Color Edge = Color.FromArgb(46, 50, 58);      // Ui.BlockEdge
    private static readonly Color Lift = Color.FromArgb(46, 50, 59);      // a row under the pointer
    private static readonly Color Ink = Color.FromArgb(220, 220, 220);    // Ui.Ink
    private static readonly Color Faint = Color.FromArgb(138, 145, 157);  // Ui.Faint

    /// <summary>Dresses a menu, and every menu that opens from it, in the window's look.</summary>
    public static void Dress(ContextMenuStrip menu)
    {
        menu.Renderer = new Renderer();
        menu.BackColor = Fill;
        menu.ForeColor = Ink;
        menu.Font = new Font("Segoe UI", 9.75f);
        menu.Padding = new Padding(4, 6, 4, 6);
        menu.ShowImageMargin = false;
        menu.Opened += (_, _) => Interop.Dwm.RoundCorners(menu.Handle);

        foreach (ToolStripItem item in menu.Items) Dress(item);
    }

    private static void Dress(ToolStripItem item)
    {
        item.ForeColor = Ink;
        if (item is not ToolStripMenuItem menuItem) return;

        menuItem.Padding = new Padding(6, 5, 12, 5);
        var drop = menuItem.DropDown;
        drop.BackColor = Fill;
        drop.Font = new Font("Segoe UI", 9.75f);
        drop.Padding = new Padding(4, 6, 4, 6);
        drop.Opened += (_, _) => Interop.Dwm.RoundCorners(drop.Handle);
        drop.ItemAdded += (_, e) => Dress(e.Item!);
        foreach (ToolStripItem inner in menuItem.DropDownItems) Dress(inner);
    }

    private sealed class Colours : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Fill;
        public override Color MenuBorder => Edge;
        public override Color MenuItemBorder => Lift;
        public override Color MenuItemSelected => Lift;
        public override Color MenuItemSelectedGradientBegin => Lift;
        public override Color MenuItemSelectedGradientEnd => Lift;
        public override Color MenuItemPressedGradientBegin => Lift;
        public override Color MenuItemPressedGradientEnd => Lift;
        public override Color ImageMarginGradientBegin => Fill;
        public override Color ImageMarginGradientMiddle => Fill;
        public override Color ImageMarginGradientEnd => Fill;
        public override Color SeparatorDark => Edge;
        public override Color SeparatorLight => Fill;
        public override Color CheckBackground => Fill;
        public override Color CheckSelectedBackground => Lift;
        public override Color CheckPressedBackground => Lift;
    }

    private sealed class Renderer : ToolStripProfessionalRenderer
    {
        public Renderer() : base(new Colours()) { RoundedEdges = true; }

        // The row's lift drawn here, one colour for every state: under the
        // pointer, pressed, and with its submenu open. The stock renderer painted
        // that last one in a pale blue of its own (the pressed gradient's middle),
        // and light words on it could not be read.
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var open = e.Item is ToolStripMenuItem { DropDown.Visible: true };
            if (!e.Item.Selected && !e.Item.Pressed && !open) return;

            var row = new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height);
            using var lift = new SolidBrush(Lift);
            e.Graphics.FillRectangle(lift, row);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Ink : Faint;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Faint;
            base.OnRenderArrow(e);
        }

        // The profile in force: a tick in the accent, not the stock black one in a box.
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var box = e.ImageRectangle;
            using var pen = new Pen(From(Ui.AccentColour), 2f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float x = box.Left + box.Width * 0.2f, y = box.Top + box.Height * 0.52f;
            e.Graphics.DrawLines(pen, new[]
            {
                new PointF(x, y),
                new PointF(box.Left + box.Width * 0.42f, box.Top + box.Height * 0.72f),
                new PointF(box.Left + box.Width * 0.8f, box.Top + box.Height * 0.3f),
            });
        }
    }
}
