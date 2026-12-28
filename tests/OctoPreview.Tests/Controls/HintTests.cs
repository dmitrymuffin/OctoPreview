using System.Linq;
using System.Windows.Documents;
using OctoPreview.Controls;
using OctoPreview.Localization;
using Xunit;

namespace OctoPreview.Tests.Controls;

/// <summary>
/// A long hint shows its first sentence and "More"; "More" opens the rest in
/// place, and the whole of it is in the tooltip either way. A short one, or
/// one long sentence, is shown as it is.
/// </summary>
public sealed class HintTests
{
    private const string Long =
        "Show nothing on the client in front: no ring, no tint, no word. The option next to this one only mutes the sound, " +
        "which is what most players want on the window they are already looking at. Disconnects are always shown.";

    private static string Said(System.Windows.Controls.TextBlock hint) =>
        string.Concat(hint.Inlines.Select(i => i switch
        {
            Run run => run.Text,
            Hyperlink link => string.Concat(link.Inlines.OfType<Run>().Select(r => r.Text)),
            _ => "",
        }));

    [Fact]
    public void ALongHintFoldsToItsFirstSentenceAndOpensInPlace()
    {
        Sta.Run(() =>
        {
            var hint = Ui.Hint(Long);
            Assert.StartsWith("Show nothing on the client in front: no ring, no tint, no word.", Said(hint));
            Assert.DoesNotContain("Disconnects", Said(hint));
            Assert.EndsWith(L.T("HintMore"), Said(hint));

            var more = hint.Inlines.OfType<Hyperlink>().Single();
            more.RaiseEvent(new System.Windows.RoutedEventArgs(Hyperlink.ClickEvent));
            Assert.Contains("Disconnects are always shown.", Said(hint));
            Assert.EndsWith(L.T("HintLess"), Said(hint));
        });
    }

    [Fact]
    public void AShortHintOrOneLongSentenceIsShownWhole()
    {
        Sta.Run(() =>
        {
            Assert.Equal("Short.", Ui.Hint("Short.").Text);
            var sentence = new string('a', 200) + ".";
            Assert.Null(Ui.Lead(sentence));
            Assert.Equal(sentence, Ui.Hint(sentence).Text);
        });
    }
}
