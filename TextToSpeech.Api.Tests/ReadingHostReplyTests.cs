using TextToSpeech.Api;
using Xunit;

namespace TextToSpeech.Api.Tests
{
    public class ReadingHostReplyTests
    {
        private readonly HostRig rig = new();

        private const string Marked = "Done with the parser.\n\nWhich branch?\n\nAdd tests?";

        // The caller marks the spots; the app adds and detects nothing.
        private Task<SpeakResponse> Ask(bool expectsReply = true, string source = "claude-code") =>
            rig.Host.SpeakAsync(new SpeakRequest(Marked, source, null, null, null, null, null, null,
                Pauses: new[]
                {
                    new PauseRequest("q1", "Which branch?", Marked.IndexOf("Which", StringComparison.Ordinal)),
                    new PauseRequest("q2", "Add tests?", Marked.IndexOf("Add", StringComparison.Ordinal)),
                }, ExpectsReply: expectsReply));

        private void ReachFirstQuestion()
        {
            rig.Finish(0);
            rig.Finish(1);
        }

        [Fact]
        public async Task Status_says_a_caller_is_waiting_for_the_reply_only_when_it_asked()
        {
            await Ask();
            ReachFirstQuestion();
            var waiting = rig.Host.Snapshot().ReplyWaiting;
            Assert.NotNull(waiting);
            Assert.Equal("q1", waiting!.PauseId);
            Assert.Equal("Which branch?", waiting.Label);
            Assert.Equal("claude-code", waiting.Source);
            Assert.Equal(1, waiting.Number);
            Assert.Equal(2, waiting.Of);
        }

        [Fact]
        public async Task Status_has_no_reply_waiting_when_the_caller_did_not_ask()
        {
            await Ask(expectsReply: false);
            ReachFirstQuestion();
            Assert.Null(rig.Host.Snapshot().ReplyWaiting);
        }

        [Fact]
        public async Task Has_replies_looks_without_removing()
        {
            await Ask();
            ReachFirstQuestion();
            Assert.False(rig.Host.HasReplies("claude-code", null));
            var reply = await rig.Host.SubmitReplyAsync(new ReplyRequest("  use master  ", null, null));
            Assert.Equal("use master", reply.Text);   // trimmed
            Assert.Contains(rig.Events, e => e.Type == "reply" && e.Detail == "q1");
            Assert.True(rig.Host.HasReplies("claude-code", null));
            Assert.True(rig.Host.HasReplies("claude-code", null));
            Assert.False(rig.Host.HasReplies("someone-else", null));
        }

        [Fact]
        public async Task A_question_id_two_sessions_share_needs_a_session_id()
        {
            await Ask(source: "window-a");
            await Ask(source: "window-b");
            var e = await Assert.ThrowsAsync<ApiException>(() => rig.Host.SubmitReplyAsync(new ReplyRequest("yes", null, "q1")));
            Assert.Equal("ambiguous_pause", e.Code);
            Assert.Equal(409, e.HttpStatus);
        }

        [Fact]
        public async Task A_reply_when_nobody_is_waiting_or_the_caller_did_not_ask_is_a_conflict()
        {
            await rig.Speak("Nothing to answer here.");
            var e = await Assert.ThrowsAsync<ApiException>(() => rig.Host.SubmitReplyAsync(new ReplyRequest("hello", null, null)));
            Assert.Equal("no_reply_expected", e.Code);
            Assert.Equal(409, e.HttpStatus);

            await rig.Host.ControlAsync("clear");
            await Ask(expectsReply: false);
            rig.Finish(1);
            rig.Finish(2);
            Assert.Equal("paused_at_pause", rig.Host.Snapshot().State);
            e = await Assert.ThrowsAsync<ApiException>(() => rig.Host.SubmitReplyAsync(new ReplyRequest("master", null, null)));
            Assert.Equal("no_reply_expected", e.Code);
        }
    }
}
