using TextToSpeech.Speech;

namespace TextToSpeech.Core.Tests
{
    public class PlaybackFreshnessTests
    {
        [Fact]
        public void NothingHasPlayed_IsFresh()
        {
            Assert.True(new PlaybackFreshness().IsFresh(10_000));
        }

        [Fact]
        public void ASentenceThatJustFinishedByItself_IsNotFresh_SoLookAheadStaysInUse()
        {
            var f = new PlaybackFreshness();
            f.Ended(cutOff: false, nowMs: 10_000);
            Assert.False(f.IsFresh(10_500));
        }

        [Fact]
        public void AfterAQuietSpell_IsFreshAgain()
        {
            var f = new PlaybackFreshness();
            f.Ended(cutOff: false, nowMs: 10_000);
            Assert.True(f.IsFresh(10_000 + PlaybackFreshness.QuietMs + 1));
        }

        [Fact]
        public void ClickingAWordWhileReading_CutsTheSentenceOff_SoTheNewStartIsFresh()
        {
            var f = new PlaybackFreshness();
            f.Ended(cutOff: false, nowMs: 10_000);   // reading along
            f.Ended(cutOff: true, nowMs: 10_800);    // the click cancels the sentence being spoken
            Assert.True(f.IsFresh(10_801));
        }

        [Fact]
        public void ClockStartingAtZero_IsNotMistakenForNeverPlayed()
        {
            var f = new PlaybackFreshness();
            f.Ended(cutOff: false, nowMs: 0);
            Assert.False(f.IsFresh(100));
        }
    }
}
