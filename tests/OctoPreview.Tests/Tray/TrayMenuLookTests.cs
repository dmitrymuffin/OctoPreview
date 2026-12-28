using System;
using System.Drawing;
using System.Windows.Forms;
using OctoPreview.Tray;
using Xunit;

namespace OctoPreview.Tests.Tray;

/// <summary>
/// The tray menu in the window's look: dark, with light words - drawn off
/// screen, and pictured when OCTOPREVIEW_SHOT_TRAY names a file.
/// </summary>
public sealed class TrayMenuLookTests
{
    [Fact]
    public void TheMenuIsDarkWithLightWords()
    {
        Sta.Run(() =>
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Открыть");
            menu.Items.Add(new ToolStripSeparator());
            var profiles = new ToolStripMenuItem("Профиль");
            menu.Items.Add(profiles);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Собрать диагностику");
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Закрыть все клиенты");
            menu.Items.Add("Закрыть все клиенты и применить раскладку");
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Выход");
            TrayMenuLook.Dress(menu);

            // Added after dressing, as the profiles are: dressed all the same.
            profiles.DropDownItems.Add(new ToolStripMenuItem("Default") { Checked = true });

            menu.Show(new Point(-4000, -4000));
            try
            {
                using var picture = new Bitmap(menu.Width, menu.Height);
                menu.DrawToBitmap(picture, new Rectangle(0, 0, menu.Width, menu.Height));

                // Dark behind, light on top: the middle of the first row is the fill,
                // and somewhere in the words there is ink far lighter than it.
                var fill = picture.GetPixel(menu.Width - 8, 14);
                Assert.True(fill.GetBrightness() < 0.2f, $"fill {fill}");
                var lightest = 0f;
                for (var x = 0; x < menu.Width; x++)
                    for (var y = 0; y < Math.Min(menu.Height, 40); y++)
                        lightest = Math.Max(lightest, picture.GetPixel(x, y).GetBrightness());
                Assert.True(lightest > 0.7f, $"lightest {lightest}");

                Assert.Equal(System.Drawing.Color.FromArgb(220, 220, 220).ToArgb(), profiles.DropDownItems[0].ForeColor.ToArgb());

                // With its submenu open the row is lifted, not painted the stock pale
                // blue that light words could not be read on.
                profiles.Select();
                profiles.ShowDropDown();
                using var open = new Bitmap(menu.Width, menu.Height);
                menu.DrawToBitmap(open, new Rectangle(0, 0, menu.Width, menu.Height));
                var lifted = open.GetPixel(menu.Width / 2 + 40, profiles.Bounds.Top + 3);
                Assert.True(lifted.GetBrightness() < 0.3f, $"open row {lifted}");
                if (Environment.GetEnvironmentVariable("OCTOPREVIEW_SHOT_TRAY") is { Length: > 0 } openPath) open.Save(openPath.Replace(".png", "-open.png"));
                profiles.HideDropDown();

                if (Environment.GetEnvironmentVariable("OCTOPREVIEW_SHOT_TRAY") is { Length: > 0 } path) picture.Save(path);
            }
            finally { menu.Close(); menu.Dispose(); }
        });
    }
}
