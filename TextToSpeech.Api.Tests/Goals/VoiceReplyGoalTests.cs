using System.Text.Json;
using Xunit;

// GOAL tests for voice replies (docs/goals/voice-replies.md, ids VR-n), through the HTTP edge and the whole stack.
// Do not change or weaken one without discussing the goal first (docs/goals/README.md).
namespace TextToSpeech.Api.Tests.Goals
{
    public class VoiceReplyGoalTests
    {
        private readonly FullStackRig rig = new();

        private const string Marked = "Done.\n\nWhich branch?\n\nAdd tests?";

        private Task<ApiResponse> Ask(string source, bool expectsReply = true) => rig.Send("POST", "/v1/speak", new
        {
            text = Marked,
            source,
            expectsReply,
            pauses = new[]
            {
                new { id = "q1", label = "Which branch?", at = Marked.IndexOf("Which", StringComparison.Ordinal) },
                new { id = "q2", label = "Add tests?", at = Marked.IndexOf("Add", StringComparison.Ordinal) },
            },
        });

        private async Task<JsonElement[]> Take(string source) =>
            FullStackRig.Json(await rig.Send("POST", "/v1/replies/take", new { source })).GetProperty("replies").EnumerateArray().ToArray();

        private Task<ApiResponse> Reply(string text, string? pauseId = null, string? sessionId = null) =>
            rig.Send("POST", "/v1/replies", new { text, pauseId, sessionId });

        [Theory, Trait("Tier", "Goal"), Trait("Goal", "VR-1")]
        [InlineData("claude-code")]
        [InlineData("my-own-script")]
        [InlineData("Ünïcødé window ✓")]
        public async Task Any_caller_gets_the_answer_back_with_the_question_it_answers(string source)
        {
            await Ask(source);
            rig.FinishAll();
            var r = await Reply("use master");
            Assert.Equal(202, r.Status);

            var replies = await Take(source);
            var only = Assert.Single(replies);
            Assert.Equal("use master", only.GetProperty("text").GetString());
            Assert.Equal("q1", only.GetProperty("pauseId").GetString());
            Assert.Equal("Which branch?", only.GetProperty("label").GetString());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-1")]
        public async Task Status_shows_that_a_caller_is_waiting_for_an_answer()
        {
            await Ask("claude-code");
            rig.FinishAll();
            var waiting = (await rig.Status()).GetProperty("replyWaiting");
            Assert.Equal("claude-code", waiting.GetProperty("source").GetString());
            Assert.Equal("q1", waiting.GetProperty("pauseId").GetString());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-2")]
        public async Task Two_windows_never_get_each_others_answers()
        {
            await Ask("window-a");
            rig.FinishAll();
            await Reply("answer for a");
            await rig.Send("POST", "/v1/next");   // a's second question is skipped past
            rig.FinishAll();

            await Ask("window-b");
            rig.FinishAll();
            await Reply("answer for b");

            Assert.Equal(new[] { "answer for b" }, (await Take("window-b")).Select(r => r.GetProperty("text").GetString()));
            Assert.Equal(new[] { "answer for a" }, (await Take("window-a")).Select(r => r.GetProperty("text").GetString()));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-2")]
        public async Task Taking_replies_without_saying_whose_is_refused()
        {
            await Ask("claude-code");
            rig.FinishAll();
            await Reply("x");
            var r = await rig.Send("POST", "/v1/replies/take", new { });
            Assert.Equal(400, r.Status);
            Assert.Equal("reply_filter_required", Req.ErrorCode(r));
            Assert.Single(await Take("claude-code"));   // the refused call took nothing
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-3")]
        public async Task An_answer_is_handed_over_once_and_listing_does_not_use_it_up()
        {
            await Ask("claude-code");
            rig.FinishAll();
            await Reply("once");
            for (int i = 0; i < 3; i++)
            {
                Assert.Single(FullStackRig.Json(await rig.Send("GET", "/v1/replies")).GetProperty("replies").EnumerateArray());
            }
            Assert.Single(await Take("claude-code"));
            Assert.Empty(await Take("claude-code"));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-4")]
        public async Task Answering_marks_the_pause_answered_and_reading_carries_on()
        {
            await Ask("claude-code");
            rig.FinishAll();
            await Reply("master");
            Assert.Equal("Add tests?", rig.Spoken.Last());
            var pauses = (await rig.Status()).GetProperty("pauses").EnumerateArray().Select(p => p.GetProperty("state").GetString());
            Assert.Equal("answered", pauses.First());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-4")]
        public async Task A_later_pause_answered_ahead_of_time_is_not_waited_at()
        {
            await Ask("claude-code");
            Assert.Equal(202, (await Reply("yes", "q2")).Status);
            rig.FinishAll();
            await Reply("master");   // the first question
            rig.FinishAll();
            Assert.Equal("idle", (await rig.Status()).GetProperty("state").GetString());
            Assert.Equal(2, (await Take("claude-code")).Length);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-5")]
        public async Task An_answer_nobody_asked_for_is_refused_with_a_stable_code()
        {
            var r = await Reply("hello?");
            Assert.Equal(409, r.Status);
            Assert.Equal("no_reply_expected", Req.ErrorCode(r));

            await Ask("claude-code", expectsReply: false);
            rig.FinishAll();
            r = await Reply("hello?");
            Assert.Equal(409, r.Status);
            Assert.Equal("no_reply_expected", Req.ErrorCode(r));
            Assert.Empty(FullStackRig.Json(await rig.Send("GET", "/v1/replies")).GetProperty("replies").EnumerateArray());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-5")]
        public async Task An_answer_to_an_unknown_pause_is_not_found_and_kept_nowhere()
        {
            await Ask("claude-code");
            var r = await Reply("yes", "nope");
            Assert.Equal(404, r.Status);
            Assert.Equal("no_such_pause", Req.ErrorCode(r));
            Assert.Empty(await Take("claude-code"));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-5")]
        public async Task Expecting_a_reply_without_marking_where_is_refused()
        {
            var r = await rig.Send("POST", "/v1/speak", new { text = "No pause here.", expectsReply = true });
            Assert.Equal(400, r.Status);
            Assert.Equal("reply_needs_pause", Req.ErrorCode(r));
            Assert.Empty(rig.Engine.Calls);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-6")]
        public async Task At_most_fifty_replies_are_kept_dropping_the_oldest()
        {
            for (int i = 0; i < 55; i++)
            {
                await Ask("c");
                rig.FinishAll();
                Assert.Equal(202, (await Reply("r" + i)).Status);
                await rig.Send("POST", "/v1/clear");
            }
            var texts = (await Take("c")).Select(r => r.GetProperty("text").GetString()).ToList();
            Assert.Equal(50, texts.Count);
            Assert.Equal("r5", texts[0]);
            Assert.Equal("r54", texts[^1]);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-6")]
        public async Task Replies_are_gone_after_four_hours()
        {
            await Ask("claude-code");
            rig.FinishAll();
            await Reply("stale");
            rig.Probe.Clock = rig.Probe.Clock.AddHours(4).AddMinutes(1);
            Assert.Empty(await Take("claude-code"));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "VR-6")]
        public async Task A_reply_longer_than_the_limit_is_refused()
        {
            await Ask("claude-code");
            rig.FinishAll();
            var r = await Reply(new string('a', ApiRouter.MaxReplyChars + 1));
            Assert.Equal(400, r.Status);
            Assert.Equal("paused_at_pause", (await rig.Status()).GetProperty("state").GetString());   // still waiting for a real answer
        }
    }
}
