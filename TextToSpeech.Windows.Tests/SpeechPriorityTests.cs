using TextToSpeech.Speech;
using Xunit;

namespace TextToSpeech.Windows.Tests;

// Efficiency Mode roughly doubled Kokoro's time per sentence on Kevin's laptop (see NeuralBenchmark.MeasureEfficiencyMode).
[Collection(ProcessPriorityCollection.Name)]
public class SpeechPriorityTests
{
    [Fact]
    public void EnsureFullSpeed_turns_Efficiency_Mode_off_and_then_has_nothing_to_do()
    {
        try
        {
            SpeechPriority.EnterEfficiencyModeForBenchmark();
            Assert.True(SpeechPriority.IsThrottled());

            Assert.True(SpeechPriority.EnsureFullSpeed());
            Assert.False(SpeechPriority.IsThrottled());
            Assert.False(SpeechPriority.EnsureFullSpeed());
        }
        finally
        {
            SpeechPriority.EnsureFullSpeed();
        }
    }
}
