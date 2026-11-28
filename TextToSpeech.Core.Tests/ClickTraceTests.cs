using TextToSpeech.Core.Diagnostics;

namespace TextToSpeech.Core.Tests
{
    public class ClickTraceTests
    {
        [Fact]
        public void MarkOnce_FiresOncePerClick_AndAgainForTheNextClick()
        {
            int done = 0;
            ClickTrace.Start("test click");
            Assert.True(ClickTrace.MarkOnce("first", ref done));
            Assert.False(ClickTrace.MarkOnce("first", ref done));
            ClickTrace.Start("test click 2");
            Assert.True(ClickTrace.MarkOnce("first", ref done));
        }

        [Fact]
        public void Mark_WithoutAClick_DoesNothingAndDoesNotThrow()
        {
            ClickTrace.Mark("no trace is running or an old one is: either way this must be harmless");
        }
    }
}
