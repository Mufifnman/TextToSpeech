using System.Text.RegularExpressions;
using TextToSpeech.Api.Arbitration;
using Xunit;

// GOAL tests for the markdown view and question pauses (docs/goals/question-pauses.md, ids QP-n), through the HTTP edge
// and the whole stack. "Spoken" is what the engine was asked to say. Do not change or weaken one without discussing the goal.
namespace TextToSpeech.Api.Tests.Goals
{
    public class QuestionPauseGoalTests
    {
        private readonly FullStackRig rig = new();

        private const string Marked = "Done with the parser.\n\nWhich branch should I use?\n\nShould I add tests?\n\nThat is all.";

        private static int At(string text, string part) => text.IndexOf(part, StringComparison.Ordinal);

        private Task<ApiResponse> SpeakMarked(bool? playAll = null, string source = "caller") => rig.Send("POST", "/v1/speak", new
        {
            text = Marked,
            source,
            playAll,
            pauses = new[]
            {
                new { id = "q1", label = "Which branch?", at = At(Marked, "Which") },
                new { id = "q2", label = "Add tests?", at = At(Marked, "Should I add") },
            },
        });

        private async Task<string> State() => (await rig.Status()).GetProperty("state").GetString()!;

        /// <summary>Only letters and digits, lower case: compares what was spoken with what was sent, ignoring layout.</summary>
        private static string Words(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-1")]
        public async Task Every_word_is_read_once_in_order_across_the_pauses()
        {
            await SpeakMarked();
            rig.FinishAll();
            await rig.Send("POST", "/v1/next");
            rig.FinishAll();
            await rig.Send("POST", "/v1/next");
            rig.FinishAll();
            Assert.Equal(Words(Marked), Words(string.Join(" ", rig.Spoken)));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-1")]
        public async Task A_pause_label_is_never_spoken_or_added_to_the_text()
        {
            await rig.Send("POST", "/v1/speak", new { text = "Ready?", pauses = new[] { new { id = "p", label = "SECRET LABEL", at = 0 } } });
            rig.FinishAll();
            await rig.Send("POST", "/v1/next");
            rig.FinishAll();
            Assert.DoesNotContain(rig.Spoken, s => s.Contains("SECRET", StringComparison.Ordinal));
        }

        [Theory, Trait("Tier", "Goal"), Trait("Goal", "QP-2")]
        [InlineData("Is this a question? Yes it is. What about this one? And this?")]
        [InlineData("Which branch?\n\nShould I add tests?\n\n- Do you want A?\n- Or B?")]
        [InlineData("?\n\n??\n\n¿Qué? Why not?!")]
        [InlineData("# Questions?\n\n1. Ready?\n2. Set?\n\n> Go?")]
        public async Task Without_marked_pauses_reading_never_stops_on_its_own(string text)
        {
            await rig.Send("POST", "/v1/speak", new { text });
            rig.FinishAll();
            Assert.Equal("idle", await State());
            Assert.True((await rig.Status()).GetProperty("pausedAt").ValueKind == System.Text.Json.JsonValueKind.Null);
            Assert.Equal(Words(text), Words(string.Join(" ", rig.Spoken).Replace("One.", "1").Replace("Two.", "2")));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-3")]
        public async Task Reading_waits_right_after_the_marked_paragraph_and_nowhere_before()
        {
            await SpeakMarked();
            rig.FinishAll();
            Assert.Equal("paused_at_pause", await State());
            Assert.Equal(new[] { "Done with the parser.", "Which branch should I use?" }, rig.Spoken);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-3")]
        public async Task A_pause_inside_a_list_item_waits_after_that_item_not_mid_item()
        {
            const string text = "- First item. It has two sentences.\n- Second item.";
            await rig.Send("POST", "/v1/speak", new { text, pauses = new[] { new { id = "p", at = At(text, "First") } } });
            rig.FinishAll();
            Assert.Equal("paused_at_pause", await State());
            Assert.Equal(new[] { "First item.", "It has two sentences." }, rig.Spoken);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-3")]
        public async Task A_pause_with_no_offset_waits_at_the_end_of_the_text()
        {
            await rig.Send("POST", "/v1/speak", new { text = "One. Two. Three.", pauses = new[] { new { id = "end" } } });
            rig.FinishAll();
            Assert.Equal(3, rig.Spoken.Count);
            Assert.Equal("end", (await rig.Status()).GetProperty("pausedAt").GetProperty("pauseId").GetString());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-4")]
        public async Task Waiting_is_the_default_and_play_all_reads_straight_through()
        {
            await SpeakMarked(playAll: true);
            rig.FinishAll();
            Assert.Equal("idle", await State());
            Assert.Equal(Words(Marked), Words(string.Join(" ", rig.Spoken)));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-4")]
        public async Task Play_all_resets_for_the_next_set_of_pause_points()
        {
            await SpeakMarked(playAll: true);
            rig.FinishAll();
            int before = rig.Spoken.Count;
            await SpeakMarked();   // no playAll given: back to waiting
            rig.FinishAll();
            Assert.Equal("paused_at_pause", await State());
            Assert.Equal(before + 2, rig.Spoken.Count);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-5")]
        public async Task Time_passing_alone_never_continues_a_wait()
        {
            await SpeakMarked();
            rig.FinishAll();
            int spoken = rig.Spoken.Count;
            for (int i = 0; i < 10; i++)
            {
                rig.Probe.Clock = rig.Probe.Clock.AddMinutes(20);
                rig.Host.Tick();
                await rig.Send("GET", "/v1/status");
            }
            Assert.Equal(spoken, rig.Spoken.Count);
            Assert.Equal("paused_at_pause", await State());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-5")]
        public async Task A_person_pressing_play_ends_the_wait()
        {
            await SpeakMarked();
            rig.FinishAll();
            rig.Reading.TogglePlayPause();   // the window button, tray item and hotkey all land here
            Assert.Equal("Should I add tests?", rig.Spoken.Last());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-5")]
        public async Task A_caller_saying_answered_ends_the_wait_and_a_pause_answered_early_is_not_waited_at()
        {
            await SpeakMarked();
            Assert.Equal(200, (await rig.Send("POST", "/v1/pauses/q2/answered")).Status);
            rig.FinishAll();
            Assert.Equal(200, (await rig.Send("POST", "/v1/pauses/q1/answered")).Status);
            rig.FinishAll();
            Assert.Equal("idle", await State());
            Assert.Equal("That is all.", rig.Spoken.Last());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-5")]
        public async Task Next_when_nothing_is_waiting_is_refused_plainly()
        {
            await rig.Send("POST", "/v1/speak", new { text = "Nothing to wait for." });
            var r = await rig.Send("POST", "/v1/next");
            Assert.Equal(409, r.Status);
            Assert.Equal("not_paused_at_pause", Req.ErrorCode(r));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-6")]
        public async Task Status_says_which_pause_reading_waits_at_and_how_many_there_are()
        {
            await SpeakMarked();
            rig.FinishAll();
            var at = (await rig.Status()).GetProperty("pausedAt");
            Assert.Equal("q1", at.GetProperty("pauseId").GetString());
            Assert.Equal("Which branch?", at.GetProperty("label").GetString());
            Assert.Equal(1, at.GetProperty("number").GetInt32());
            Assert.Equal(2, at.GetProperty("of").GetInt32());

            await rig.Send("POST", "/v1/next");
            rig.FinishAll();
            at = (await rig.Status()).GetProperty("pausedAt");
            Assert.Equal("q2", at.GetProperty("pauseId").GetString());
            Assert.Equal(2, at.GetProperty("number").GetInt32());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-6")]
        public async Task Waiting_text_from_an_agent_keeps_its_pauses_through_turn_taking()
        {
            rig.Policy = new ReadPolicy();
            await rig.Send("POST", "/v1/speak", new { text = "First agent talking. Still talking.", agent = FullStackRig.Agent("a") });
            await rig.Send("POST", "/v1/speak", new
            {
                text = Marked,
                agent = FullStackRig.Agent("b"),
                pauses = new[] { new { id = "q1", label = "Which branch?", at = At(Marked, "Which") } },
            });
            rig.FinishAll();
            Assert.Equal("paused_at_pause", await State());
            Assert.Equal("q1", (await rig.Status()).GetProperty("pausedAt").GetProperty("pauseId").GetString());
        }

        [Theory, Trait("Tier", "Goal"), Trait("Goal", "QP-7")]
        [InlineData("# Big heading\n\nSome **bold** and _italic_ and `code`.")]
        [InlineData("See [the docs](https://example.com/very/long/path?x=1) now.")]
        [InlineData("- bullet one\n- bullet two\n  - nested\n- [ ] todo\n- [x] done")]
        [InlineData("> quoted line\n\n~~struck~~ text")]
        [InlineData("```csharp\nvar a = 1;\n```")]
        public async Task Markup_symbols_and_link_targets_are_never_spoken(string text)
        {
            await rig.Send("POST", "/v1/speak", new { text });
            rig.FinishAll();
            Assert.NotEmpty(rig.Spoken);
            Assert.Equal("idle", await State());
            string spoken = string.Join(" ", rig.Spoken);
            foreach (var symbol in new[] { "#", "**", "](", "https://", "- ", "> ", "~~", "```", "[ ]", "[x]", "•", "☐", "☑" })
            {
                Assert.DoesNotContain(symbol, spoken);
            }
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QP-7")]
        public async Task Numbered_items_say_their_number()
        {
            await rig.Send("POST", "/v1/speak", new { text = "1. Alpha.\n2. Beta.\n3. Gamma." });
            rig.FinishAll();
            Assert.Equal(new[] { "One. Alpha.", "Two. Beta.", "Three. Gamma." }, rig.Spoken);
        }
    }
}
