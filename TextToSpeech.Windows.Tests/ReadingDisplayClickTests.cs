using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using TextToSpeech;
using Xunit;

namespace TextToSpeech.Windows.Tests;

public class ReadingDisplayClickTests
{
    [Fact]
    public void ClickingAWord_DoesNotThrow_AndIsNotAScrollBar()
    {
        // A word is a Run (a ContentElement, not a Visual). The click handler walks up from it.
        Sta.Run(() =>
        {
            var block = new TextBlock();
            var word = new Run("word");
            block.Inlines.Add(word);

            Assert.False(ReadingDisplay.IsInScrollBar(word));
        });
    }

    [Fact]
    public void AScrollBarIsRecognised()
    {
        Sta.Run(() => Assert.True(ReadingDisplay.IsInScrollBar(new ScrollBar())));
    }
}
