using TextToSpeech.Api.Arbitration;
using Xunit;

// GOAL tests for the quiet-hours inbox (docs/goals/quiet-hours-inbox.md), run through the whole stack as the app wires it:
// router, arbitration, reading host, reading controller and a scripted engine. "Played" means the engine was asked to speak it.
// They add adversarial angles to QuietInboxGoalTests (other restrictions at the same time, restarts, clock edges).
// Do not change or weaken one without discussing the goal first (docs/goals/README.md).
namespace TextToSpeech.Api.Tests.Goals
{
    public class QuietInboxEndToEndGoalTests
    {
        private readonly FullStackRig rig = new FullStackRig().QuietNow();

        private static object Read(string text) => new { text, source = "script" };
        private static object AgentRead(string text, string id = "a1") => new { text, agent = FullStackRig.Agent(id) };

        private static string InboxId(ApiResponse r) => FullStackRig.Json(r).GetProperty("inboxId").GetString()!;

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-1")]
        public async Task A_quiet_hours_read_never_reaches_the_speaker()
        {
            await rig.Send("POST", "/v1/speak", Read("first"));
            await rig.Send("POST", "/v1/speak", AgentRead("second"));
            Assert.Empty(rig.Engine.Calls);
            Assert.Equal("idle", (await rig.Status()).GetProperty("state").GetString());
            Assert.Equal(2, await rig.InboxCount());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-1")]
        public async Task A_quiet_hours_read_is_kept_even_when_the_caller_is_also_muted_or_lacks_headphones()
        {
            // Adversarial: several restrictions at once must not turn "kept" into "dropped".
            rig.Policy = rig.Policy with { RequireHeadphones = true };
            rig.Probe.Headphones = false;
            await rig.Send("POST", "/v1/policy/mute", new { minutes = 30 });
            var r = await rig.Send("POST", "/v1/speak", AgentRead("still kept"));
            Assert.Equal("queued", FullStackRig.Json(r).GetProperty("decision").GetString());
            Assert.Equal(1, await rig.InboxCount());
            Assert.Empty(rig.Engine.Calls);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-1")]
        public async Task The_full_text_is_kept_exactly_as_sent()
        {
            string text = "Line one.\n\n- a list item with émoji 🎧 and \"quotes\"\n\n```\ncode { }\n```";
            await rig.Send("POST", "/v1/speak", Read(text));
            Assert.Equal(text, (await rig.Inbox()).GetProperty("items")[0].GetProperty("text").GetString());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-2")]
        public async Task Two_different_agents_and_a_plain_caller_are_all_kept_in_arrival_order()
        {
            await rig.Send("POST", "/v1/speak", AgentRead("from a", "a"));
            await rig.Send("POST", "/v1/speak", Read("from script"));
            await rig.Send("POST", "/v1/speak", AgentRead("from b", "b"));
            var texts = (await rig.Inbox()).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("text").GetString()).ToArray();
            Assert.Equal(new[] { "from a", "from script", "from b" }, texts);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-4")]
        public async Task Nothing_plays_when_quiet_hours_end_even_after_other_reading_finishes()
        {
            await rig.Send("POST", "/v1/speak", AgentRead("waiting"));
            rig.Probe.Clock = rig.Probe.Clock.AddHours(3);   // quiet hours are over
            rig.Host.Tick();

            // Something else is read and finishes: the arbiter moves on, but the inbox must stay put.
            await rig.Send("POST", "/v1/speak", Read("something new"));
            rig.FinishAll();
            rig.Host.Tick();

            Assert.Equal(new[] { "something new" }, rig.Spoken);
            Assert.Equal(1, await rig.InboxCount());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-5")]
        public async Task Playing_an_item_during_quiet_hours_speaks_it_even_if_the_caller_would_be_muted()
        {
            var id = InboxId(await rig.Send("POST", "/v1/speak", AgentRead("play me now")));
            await rig.Send("POST", "/v1/policy/mute", new { minutes = 60 });
            rig.Policy = rig.Policy with { RequireHeadphones = true };
            rig.Probe.Headphones = false;

            Assert.Equal(200, (await rig.Send("POST", "/v1/inbox/" + id + "/play")).Status);
            Assert.Equal(new[] { "play me now" }, rig.Spoken);
            Assert.Equal(0, await rig.InboxCount());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-5")]
        public async Task Play_all_speaks_every_item_oldest_first_and_empties_the_inbox()
        {
            await rig.Send("POST", "/v1/speak", Read("One."));
            rig.Probe.Clock = rig.Probe.Clock.AddMinutes(1);
            await rig.Send("POST", "/v1/speak", Read("Two."));
            Assert.Equal(200, (await rig.Send("POST", "/v1/inbox/play")).Status);
            rig.FinishAll();
            Assert.Equal(new[] { "One.", "Two." }, rig.Spoken);
            Assert.Equal(0, await rig.InboxCount());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-5")]
        public async Task A_played_item_keeps_the_pause_points_its_sender_marked()
        {
            const string text = "Done.\n\nWhich branch?\n\nThanks.";
            var r = await rig.Send("POST", "/v1/speak", new
            {
                text,
                agent = FullStackRig.Agent("a1"),
                pauses = new[] { new { id = "q1", label = "Which branch?", at = text.IndexOf("Which", StringComparison.Ordinal) } },
            });
            await rig.Send("POST", "/v1/inbox/" + InboxId(r) + "/play");
            rig.FinishAll();
            Assert.Equal("paused_at_pause", (await rig.Status()).GetProperty("state").GetString());
            Assert.DoesNotContain("Thanks.", rig.Spoken);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-6")]
        public async Task Skip_lasts_only_until_the_quiet_window_would_have_ended_and_then_queues_again_next_night()
        {
            await rig.Send("POST", "/v1/quiet/skip");
            await rig.Send("POST", "/v1/speak", Read("now"));
            Assert.Equal(new[] { "now" }, rig.Spoken);

            rig.Probe.Clock = rig.Probe.Clock.AddDays(1);   // the same time tomorrow: inside the next quiet window
            var r = await rig.Send("POST", "/v1/speak", Read("tomorrow"));
            Assert.Equal("queued", FullStackRig.Json(r).GetProperty("decision").GetString());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-6")]
        public async Task Skip_when_no_quiet_hours_are_set_says_so_plainly()
        {
            rig.Policy = new ReadPolicy();
            var r = await rig.Send("POST", "/v1/quiet/skip");
            Assert.Equal(400, r.Status);
            Assert.Equal("no_quiet_hours", Req.ErrorCode(r));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-7")]
        public async Task Items_survive_a_year_of_waiting_and_many_status_checks()
        {
            await rig.Send("POST", "/v1/speak", Read("patient"));
            for (int day = 0; day < 365; day += 30)
            {
                rig.Probe.Clock = rig.Probe.Clock.AddDays(30);
                rig.Host.Tick();
                await rig.Send("GET", "/v1/status");
            }
            Assert.Equal(1, await rig.InboxCount());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-7")]
        public async Task When_expiry_is_switched_on_only_older_items_go()
        {
            rig.Agents.InboxExpiry = () => TimeSpan.FromDays(7);
            await rig.Send("POST", "/v1/speak", Read("old"));
            rig.Probe.Clock = rig.Probe.Clock.AddDays(6);
            await rig.Send("POST", "/v1/speak", Read("new"));
            rig.Probe.Clock = rig.Probe.Clock.AddDays(2);
            var texts = (await rig.Inbox()).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("text").GetString());
            Assert.Equal(new[] { "new" }, texts);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-8")]
        public async Task A_sender_can_remove_its_own_item_with_the_id_it_was_given()
        {
            var mine = InboxId(await rig.Send("POST", "/v1/speak", AgentRead("answered elsewhere", "a")));
            await rig.Send("POST", "/v1/speak", AgentRead("someone else's", "b"));
            Assert.Equal(200, (await rig.Send("DELETE", "/v1/inbox/" + mine)).Status);
            var left = (await rig.Inbox()).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("text").GetString());
            Assert.Equal(new[] { "someone else's" }, left);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-8")]
        public async Task Removing_an_unknown_or_already_removed_id_is_not_found_and_changes_nothing()
        {
            var id = InboxId(await rig.Send("POST", "/v1/speak", Read("x")));
            await rig.Send("POST", "/v1/speak", Read("y"));
            await rig.Send("DELETE", "/v1/inbox/" + id);
            var again = await rig.Send("DELETE", "/v1/inbox/" + id);
            Assert.Equal(404, again.Status);
            Assert.Equal(404, (await rig.Send("DELETE", "/v1/inbox/does-not-exist")).Status);
            Assert.Equal(1, await rig.InboxCount());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-9")]
        public async Task Every_queued_answer_is_a_success_with_a_unique_id_and_a_reason_naming_quiet_hours()
        {
            var ids = new HashSet<string>();
            for (int i = 0; i < 20; i++)
            {
                var r = await rig.Send("POST", "/v1/speak", i % 2 == 0 ? Read("r" + i) : AgentRead("r" + i));
                Assert.InRange(r.Status, 200, 299);
                var json = FullStackRig.Json(r);
                Assert.Equal("queued", json.GetProperty("decision").GetString());
                Assert.Contains("Quiet hours", json.GetProperty("reason").GetString());
                Assert.True(ids.Add(json.GetProperty("inboxId").GetString()!));
            }
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-10")]
        public async Task After_a_restart_the_same_items_are_listed_and_can_be_played()
        {
            var id = InboxId(await rig.Send("POST", "/v1/speak", AgentRead("before restart")));
            var saved = rig.Saves.Last();

            var restarted = new FullStackRig(saved).QuietNow();
            var items = (await restarted.Inbox()).GetProperty("items");
            Assert.Equal("before restart", items[0].GetProperty("text").GetString());
            Assert.Equal(200, (await restarted.Send("POST", "/v1/inbox/" + id + "/play")).Status);
            Assert.Equal(new[] { "before restart" }, restarted.Spoken);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-10")]
        public async Task Every_change_is_saved_so_a_crash_loses_nothing()
        {
            await rig.Send("POST", "/v1/speak", Read("a"));
            Assert.Single(rig.Saves.Last());
            var id = InboxId(await rig.Send("POST", "/v1/speak", Read("b")));
            Assert.Equal(2, rig.Saves.Last().Count);
            await rig.Send("DELETE", "/v1/inbox/" + id);
            Assert.Single(rig.Saves.Last());
            await rig.Send("POST", "/v1/inbox/clear");
            Assert.Empty(rig.Saves.Last());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-10")]
        public async Task The_cap_holds_through_the_api_and_keeps_the_newest()
        {
            for (int i = 1; i <= QuietInbox.DefaultMaxItems + 3; i++)
            {
                rig.Probe.Clock = rig.Probe.Clock.AddSeconds(1);
                await rig.Send("POST", "/v1/speak", Read("t" + i));
            }
            var inbox = await rig.Inbox();
            Assert.Equal(QuietInbox.DefaultMaxItems, inbox.GetProperty("count").GetInt32());
            Assert.Equal("t4", inbox.GetProperty("items")[0].GetProperty("text").GetString());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-13")]
        public async Task Outside_quiet_hours_reads_speak_at_once_through_the_whole_stack()
        {
            rig.Policy = new ReadPolicy();
            await rig.Send("POST", "/v1/speak", Read("Plain."));
            Assert.Equal(new[] { "Plain." }, rig.Spoken);
            rig.FinishAll();
            await rig.Send("POST", "/v1/speak", AgentRead("Agent."));
            Assert.Contains("Agent.", rig.Spoken);
            Assert.Equal(0, await rig.InboxCount());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-13")]
        public async Task Switched_off_denies_agents_during_quiet_hours_too_and_keeps_nothing()
        {
            rig.Policy = rig.Policy with { Enabled = false };
            var r = await rig.Send("POST", "/v1/speak", AgentRead("no"));
            Assert.Equal("denied", FullStackRig.Json(r).GetProperty("decision").GetString());
            Assert.Equal(0, await rig.InboxCount());
            Assert.Empty(rig.Engine.Calls);
        }
    }
}
