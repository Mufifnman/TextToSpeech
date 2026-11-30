using TextToSpeech.Api.Arbitration;
using TextToSpeech.Api.Tests.Goals;
using Xunit;

// Prewarm hints under pressure (implementation tier): huge text, many callers, timeouts, and the rule that a hint only
// prepares audio and never speaks, whatever the policy says.
namespace TextToSpeech.Api.Tests.Adversarial
{
    public class PrewarmBoundsTests
    {
        private readonly FullStackRig rig = new();

        private static object Hint(string text, string? agentId = null) =>
            agentId == null ? new { text } : new { text, agent = new { id = agentId } };

        [Fact]
        public async Task A_huge_hint_prepares_only_a_bounded_head_of_the_text()
        {
            string text = string.Concat(Enumerable.Range(0, 20_000).Select(i => $"Sentence {i} here. "));
            Assert.Equal(200, (await rig.Send("POST", "/v1/prewarm", Hint(text))).Status);
            var (_, texts) = rig.Engine.Hints.Last();
            Assert.InRange(texts.Length, 1, ReadingHost.MaxHintSentences);
            Assert.True(texts.Sum(t => t.Length) <= ReadingHost.MaxHintChars);
            Assert.Equal("Sentence 0 here.", texts[0]);
        }

        [Fact]
        public async Task A_hint_cut_mid_sentence_never_prepares_the_broken_sentence()
        {
            string text = new string('a', ReadingHost.MaxHintChars - 10) + ". Then a long last sentence that is cut off by the limit.";
            await rig.Send("POST", "/v1/prewarm", Hint(text));
            var (_, texts) = rig.Engine.Hints.Last();
            Assert.DoesNotContain(texts, t => t.StartsWith("Then", StringComparison.Ordinal));
        }

        [Fact]
        public async Task Many_callers_never_hold_more_than_the_cap_of_hints()
        {
            for (int i = 0; i < ReadingHost.MaxHintCallers * 3; i++)
            {
                await rig.Send("POST", "/v1/prewarm", Hint("Hello from " + i + ".", "agent-" + i));
            }
            var hints = FullStackRig.Json(await rig.Send("GET", "/v1/prewarm")).GetProperty("hints");
            Assert.Equal(ReadingHost.MaxHintCallers, hints.GetArrayLength());
        }

        [Fact]
        public async Task Hints_time_out_and_their_audio_is_withdrawn()
        {
            await rig.Send("POST", "/v1/prewarm", Hint("Soon.", "a"));
            rig.Probe.Clock = rig.Probe.Clock + ReadingHost.HintLife + TimeSpan.FromSeconds(1);
            var r = FullStackRig.Json(await rig.Send("GET", "/v1/prewarm"));
            Assert.Equal(0, r.GetProperty("hints").GetArrayLength());
            Assert.Equal(1, r.GetProperty("stats").GetProperty("timedOut").GetInt32());
            Assert.Empty(rig.Engine.Hints.Last().Texts);
        }

        [Fact]
        public async Task A_hint_never_speaks_even_when_reading_would_be_allowed_or_forbidden()
        {
            await rig.Send("POST", "/v1/prewarm", Hint("Free to speak."));
            rig.QuietNow();
            await rig.Send("POST", "/v1/prewarm", Hint("Quiet hours.", "a"));
            rig.Policy = rig.Policy with { Enabled = false };
            await rig.Send("POST", "/v1/prewarm", Hint("Switched off.", "b"));
            Assert.Empty(rig.Engine.Calls);
        }

        [Theory]
        [InlineData("   ")]
        [InlineData("```\n```")]
        public async Task A_hint_with_nothing_speakable_is_refused(string text)
        {
            var r = await rig.Send("POST", "/v1/prewarm", Hint(text));
            Assert.Equal(400, r.Status);
        }

        [Fact]
        public async Task Cancelling_a_hint_nobody_sent_is_harmless()
        {
            Assert.Equal(200, (await rig.Send("POST", "/v1/prewarm/cancel", new { agent = new { id = "ghost" } })).Status);
            Assert.Equal(200, (await rig.Send("POST", "/v1/prewarm/cancel")).Status);
        }

        [Fact]
        public async Task The_real_read_after_a_matching_hint_confirms_it()
        {
            rig.Policy = new ReadPolicy();
            await rig.Send("POST", "/v1/prewarm", Hint("Build passed. All good.", "a"));
            await rig.Send("POST", "/v1/speak", new { text = "Build passed. All good.", agent = FullStackRig.Agent("a") });
            var stats = FullStackRig.Json(await rig.Send("GET", "/v1/prewarm")).GetProperty("stats");
            Assert.Equal(1, stats.GetProperty("confirmed").GetInt32());
        }
    }
}
