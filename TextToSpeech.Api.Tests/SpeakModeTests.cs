using TextToSpeech.Api;
using Xunit;

namespace TextToSpeech.Api.Tests
{
    public class SpeakModeTests
    {
        [Theory]
        [InlineData(null, SpeakMode.Queue, "queue")]
        [InlineData("queue", SpeakMode.Queue, "queue")]
        [InlineData("interrupt", SpeakMode.Interrupt, "interrupt")]
        [InlineData("if-idle", SpeakMode.IfIdle, "if-idle")]
        public void Wire_strings_map_to_modes_and_back(string? wire, SpeakMode expected, string canonical)
        {
            Assert.True(SpeakModes.TryParse(wire, out var mode));
            Assert.Equal(expected, mode);
            Assert.Equal(canonical, SpeakModes.ToWire(mode));
        }

        [Theory]
        [InlineData("Queue")]
        [InlineData("IfIdle")]
        [InlineData("now")]
        [InlineData("")]
        public void Anything_else_is_rejected_at_the_edge_but_acts_like_queue_inside(string wire)
        {
            Assert.False(SpeakModes.TryParse(wire, out _));
            Assert.Equal(SpeakMode.Queue, SpeakModes.Parse(wire));
        }
    }
}
