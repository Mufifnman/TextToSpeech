using TextToSpeech.Api.Arbitration;
using TextToSpeech.Api.Tests.Goals;
using Xunit;

// Races between the user's own controls (hotkeys and buttons call the reading controller directly) and API callers,
// and expiry of waiting text at its edges (implementation tier).
namespace TextToSpeech.Api.Tests.Adversarial
{
    public class RaceAndExpiryTests
    {
        private readonly FullStackRig rig = new();

        private static object AgentRead(string text, string id) => new { text, agent = FullStackRig.Agent(id, "Agent " + id) };

        private async Task<string> State() => (await rig.Status()).GetProperty("state").GetString()!;

        /// <summary>What the app does for a hotkey or button read: straight into the document and play, no API, no policy.</summary>
        private void ManualRead(string text)
        {
            rig.Document.Append(text);
            rig.Reading.Play();
        }

        [Fact]
        public async Task A_queued_api_read_does_not_undo_the_users_pause()
        {
            ManualRead("The user is reading this. And this.");
            rig.Reading.TogglePlayPause();   // Alt+Space
            int calls = rig.Engine.Calls.Count;

            await rig.Send("POST", "/v1/speak", new { text = "An agent wants to talk.", mode = "queue" });
            Assert.Equal(calls, rig.Engine.Calls.Count);
            Assert.False(rig.Reading.IsPlaying);
        }

        [Fact]
        public async Task An_if_idle_read_never_talks_over_the_user()
        {
            ManualRead("The user is reading.");
            var r = FullStackRig.Json(await rig.Send("POST", "/v1/speak", new { text = "Only if idle.", mode = "if-idle" }));
            Assert.True(r.GetProperty("skipped").GetBoolean());
            Assert.DoesNotContain("Only if idle.", rig.Spoken);

            rig.Reading.TogglePlayPause();   // paused with text left is not idle either
            r = FullStackRig.Json(await rig.Send("POST", "/v1/speak", new { text = "Only if idle.", mode = "if-idle" }));
            Assert.True(r.GetProperty("skipped").GetBoolean());
        }

        [Fact]
        public async Task An_interrupting_api_read_keeps_the_users_place_to_come_back_to()
        {
            ManualRead("First user sentence. Second user sentence.");
            await rig.Send("POST", "/v1/speak", new { text = "Urgent.", mode = "interrupt" });
            Assert.Equal("Urgent.", rig.Spoken.Last());
            rig.FinishAll();
            Assert.Contains("Second user sentence.", rig.Spoken);
            Assert.Equal("idle", await State());
        }

        [Fact]
        public async Task A_hotkey_clear_during_an_agent_read_stops_it_and_the_api_keeps_working()
        {
            rig.Policy = new ReadPolicy();
            await rig.Send("POST", "/v1/speak", AgentRead("Agent talking. More talk.", "a"));
            var first = rig.Engine.Calls[0];
            rig.Reading.Clear();   // Alt+Delete
            Assert.True(first.Cancelled);
            Assert.Equal("idle", await State());

            await rig.Send("POST", "/v1/speak", new { text = "Afterwards." });
            Assert.Equal("Afterwards.", rig.Spoken.Last());
        }

        [Fact]
        public async Task Api_stop_while_the_user_jumps_around_never_leaves_two_voices()
        {
            ManualRead(string.Join(" ", Enumerable.Range(0, 20).Select(i => $"Sentence {i}.")));
            for (int i = 0; i < 50; i++)
            {
                rig.Reading.JumpTo(i % 20, 0);             // word clicks
                await rig.Send("POST", i % 2 == 0 ? "/v1/stop" : "/v1/resume");
                Assert.True(rig.Engine.Calls.Count(c => !c.Done.Task.IsCompleted) <= 1);
            }
        }

        [Theory]
        [InlineData(239, true)]
        [InlineData(241, false)]
        public async Task Waiting_agent_text_is_read_before_its_expiry_and_dropped_after(int minutes, bool read)
        {
            rig.Policy = new ReadPolicy { PendingExpiryMinutes = 240 };
            await rig.Send("POST", "/v1/speak", AgentRead("A is talking.", "a"));
            var r = FullStackRig.Json(await rig.Send("POST", "/v1/speak", AgentRead("B waits its turn.", "b")));
            Assert.Equal("waiting", r.GetProperty("decision").GetString());

            rig.Probe.Clock = rig.Probe.Clock.AddMinutes(minutes);
            rig.FinishAll(1);   // A finishes; B's turn comes due
            Assert.Equal(read, rig.Spoken.Contains("B waits its turn."));
        }

        [Fact]
        public async Task Waiting_text_that_comes_due_in_quiet_hours_is_not_spoken()
        {
            rig.Policy = new ReadPolicy();
            await rig.Send("POST", "/v1/speak", AgentRead("A is talking.", "a"));
            await rig.Send("POST", "/v1/speak", AgentRead("B waits.", "b"));
            rig.QuietNow();          // quiet hours begin while B waits
            rig.FinishAll(1);
            Assert.DoesNotContain("B waits.", rig.Spoken);
        }

        [Fact]
        public async Task Each_agent_keeps_at_most_its_cap_of_waiting_reads()
        {
            rig.Policy = new ReadPolicy { MaxPendingPerAgent = 3 };
            await rig.Send("POST", "/v1/speak", AgentRead("A holds the floor.", "a"));
            for (int i = 0; i < 10; i++)
            {
                await rig.Send("POST", "/v1/speak", AgentRead("B " + i + ".", "b"));
            }
            var agents = FullStackRig.Json(await rig.Send("GET", "/v1/agents")).GetProperty("agents").EnumerateArray();
            Assert.Equal(3, agents.Single(a => a.GetProperty("id").GetString() == "b").GetProperty("waiting").GetInt32());
        }

        [Fact]
        public async Task Submitting_a_prompt_drops_that_agents_stale_waiting_text_only()
        {
            rig.Policy = new ReadPolicy();
            await rig.Send("POST", "/v1/speak", AgentRead("A talking.", "a"));
            await rig.Send("POST", "/v1/speak", AgentRead("B old news.", "b"));
            await rig.Send("POST", "/v1/speak", AgentRead("C waits.", "c"));
            await rig.Send("POST", "/v1/agents/prompt", FullStackRig.Agent("b", "Agent b"));
            rig.FinishAll();
            Assert.DoesNotContain("B old news.", rig.Spoken);
            Assert.Contains("C waits.", rig.Spoken);
        }

        [Fact]
        public async Task Agents_cannot_loosen_the_users_rules()
        {
            rig.Policy = new ReadPolicy { Enabled = false };
            await rig.Send("POST", "/v1/policy/mute", new { minutes = 1 });
            var policy = FullStackRig.Json(await rig.Send("GET", "/v1/policy"));
            Assert.False(policy.GetProperty("mayRead").GetBoolean());
            Assert.Equal(405, (await rig.Send("PUT", "/v1/policy", new { enabled = true })).Status);
            Assert.Equal(404, (await rig.Send("POST", "/v1/policy/unmute")).Status);
        }
    }
}
