using TextToSpeech.Api;
using Xunit;

namespace TextToSpeech.Api.Tests
{
    public class ReadingHostPauseTests
    {
        private readonly HostRig rig = new();

        private const string Marked = "Done with the parser.\n\nWhich branch?\n\nAdd tests?";

        // The caller marks the two spots; the app adds and detects nothing.
        private Task<SpeakResponse> SpeakWithQuestions(bool? playAll = null) =>
            rig.Host.SpeakAsync(new SpeakRequest(Marked, "claude-code", null, null, null, null, null, null,
                Pauses: new[]
                {
                    new PauseRequest("q1", "Which branch?", Marked.IndexOf("Which", StringComparison.Ordinal)),
                    new PauseRequest("q2", "Add tests?", Marked.IndexOf("Add", StringComparison.Ordinal)),
                }, PlayAll: playAll));

        [Fact]
        public async Task Next_continues_from_the_question_and_marks_it_answered_and_is_a_conflict_when_not_waiting()
        {
            await SpeakWithQuestions();
            rig.Finish(0);
            rig.Finish(1);

            var status = await rig.Host.ControlAsync("next");
            Assert.Equal("Add tests?", rig.Engine.Calls[2].Text);
            Assert.Equal("speaking", status.State);
            Assert.Equal(new[] { "answered", "pending" }, status.Pauses!.Select(p => p.State));

            var e = await Assert.ThrowsAsync<ApiException>(() => rig.Host.ControlAsync("next"));   // speaking, not waiting
            Assert.Equal("not_paused_at_pause", e.Code);
            Assert.Equal(409, e.HttpStatus);
        }

        [Fact]
        public async Task Answered_for_an_unknown_pause_is_not_found()
        {
            await SpeakWithQuestions();
            var e = await Assert.ThrowsAsync<ApiException>(() => rig.Host.AnsweredAsync("nope", null));
            Assert.Equal("no_such_pause", e.Code);
            Assert.Equal(404, e.HttpStatus);
        }

        [Fact]
        public async Task Explicit_pauses_anchor_to_the_text_and_pauses_with_filters_are_refused()
        {
            const string text = "First part.\n\nSecond part.";
            await rig.Host.SpeakAsync(new SpeakRequest(text, "claude-code", null, null, null, null, null, null,
                Pauses: new[] { new PauseRequest("m1", null, text.IndexOf("First", StringComparison.Ordinal)) }));
            rig.Finish(0);
            Assert.Equal("paused_at_pause", rig.Host.Snapshot().State);

            var e = await Assert.ThrowsAsync<ApiException>(() => rig.Host.SpeakAsync(new SpeakRequest(text, "x", null, true, null, null, null, null,
                Pauses: new[] { new PauseRequest("m1", null, 0) })));
            Assert.Equal("pauses_with_filters", e.Code);
            Assert.Equal(400, e.HttpStatus);
        }
    }
}
