using TextToSpeech.Core.Shell;

namespace TextToSpeech.Core.Tests
{
    public class DictationSubmitGateTests
    {
        private static readonly DateTimeOffset T0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

        private static DateTimeOffset At(double seconds) => T0.AddSeconds(seconds);

        [Fact]
        public void SubmitsOnceTheWordsHaveArrivedAndSettled()
        {
            var gate = new DictationSubmitGate();
            gate.Begin(At(0), "");

            Assert.Equal(DictationStep.Wait, gate.Poll(At(0.2), ""));
            Assert.Equal(DictationStep.Wait, gate.Poll(At(1.0), "main branch"));      // just arrived
            Assert.Equal(DictationStep.Wait, gate.Poll(At(1.3), "main branch"));      // not settled yet
            Assert.Equal(DictationStep.Submit, gate.Poll(At(1.7), "main branch"));
            Assert.False(gate.IsActive);
        }

        [Fact]
        public void APasteThatArrivesInPieces_WaitsForTheLastPiece()
        {
            var gate = new DictationSubmitGate();
            gate.Begin(At(0), "");

            Assert.Equal(DictationStep.Wait, gate.Poll(At(1.0), "use the"));
            Assert.Equal(DictationStep.Wait, gate.Poll(At(1.4), "use the main branch"));   // changed again: the settle restarts
            Assert.Equal(DictationStep.Wait, gate.Poll(At(1.8), "use the main branch"));
            Assert.Equal(DictationStep.Submit, gate.Poll(At(2.1), "use the main branch"));
        }

        [Fact]
        public void NothingHeard_GivesUpAfterTheTimeout_AndLeavesTheBoxAlone()
        {
            var gate = new DictationSubmitGate();
            gate.Begin(At(0), "");

            Assert.Equal(DictationStep.Wait, gate.Poll(At(9.9), ""));
            Assert.Equal(DictationStep.GiveUp, gate.Poll(At(10.0), "  "));
            Assert.False(gate.IsActive);
        }

        [Fact]
        public void TextAlreadyInTheBox_ThatNeverChanges_IsSentAtTheTimeout()
        {
            var gate = new DictationSubmitGate();
            gate.Begin(At(0), "typed earlier");

            Assert.Equal(DictationStep.Wait, gate.Poll(At(5), "typed earlier"));          // the paste may still come
            Assert.Equal(DictationStep.Submit, gate.Poll(At(10), "typed earlier"));
        }

        [Fact]
        public void WhenInactiveOrCancelled_ItNeverSubmits()
        {
            var gate = new DictationSubmitGate();
            Assert.Equal(DictationStep.Wait, gate.Poll(At(100), "words"));

            gate.Begin(At(0), "");
            gate.Cancel();
            Assert.Equal(DictationStep.Wait, gate.Poll(At(100), "words"));
        }
    }
}
