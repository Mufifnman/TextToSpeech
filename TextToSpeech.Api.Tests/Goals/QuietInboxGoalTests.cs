using System.Text.RegularExpressions;
using TextToSpeech.Api;
using TextToSpeech.Api.Arbitration;
using Xunit;

// GOAL tests for the quiet-hours inbox (docs/goals/quiet-hours-inbox.md, ids QI-n).
// They go through the HTTP router, the stable edge callers use, not the internals, so they survive a redesign.
// Do not change or weaken one without discussing the goal first (docs/goals/README.md).
namespace TextToSpeech.Api.Tests.Goals
{
    public class QuietInboxGoalTests
    {
        private readonly FakeHost inner = new();
        private readonly FakeProbe probe = new();
        private ReadPolicy policy;
        private readonly ApiRouter router;

        public QuietInboxGoalTests()
        {
            // A quiet window around "now" in local time, whatever time zone the machine is in.
            var local = probe.Clock.ToLocalTime().DateTime;
            policy = new ReadPolicy
            {
                QuietFrom = local.AddHours(-1).ToString("HH:mm"),
                QuietTo = local.AddHours(1).ToString("HH:mm"),
            };
            router = new ApiRouter(new ArbitratedHost(inner, probe, () => policy, () => false), new ApiSecurity(Req.Token, Req.Port));
        }

        private Task<ApiResponse> Send(string method, string path, string? body = null) =>
            router.HandleAsync(Req.Make(method, path, body));

        private static string InboxId(ApiResponse r) => Regex.Match(r.Json!, "\"inboxId\":\"([^\"]+)\"").Groups[1].Value;

        private static string Speak(string text) => "{\"text\":\"" + text + "\"}";
        private static string SpeakAsAgent(string text) =>
            "{\"text\":\"" + text + "\",\"agent\":{\"id\":\"a1\",\"label\":\"Claude A\",\"titleHint\":\"tab 1\"}}";

        private async Task<int> Count() =>
            int.Parse(Regex.Match((await Send("GET", "/v1/inbox")).Json!, "\"count\":(\\d+)").Groups[1].Value);

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-1")]
        public async Task A_read_in_quiet_hours_is_kept_and_not_played()
        {
            var r = await Send("POST", "/v1/speak", Speak("keep me"));
            Assert.Contains("\"decision\":\"queued\"", r.Json);
            Assert.DoesNotContain("speak", inner.Calls);
            Assert.Contains("keep me", (await Send("GET", "/v1/inbox")).Json);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-2")]
        public async Task Callers_with_and_without_an_identity_are_both_kept()
        {
            await Send("POST", "/v1/speak", Speak("plain"));
            await Send("POST", "/v1/speak", SpeakAsAgent("from claude"));
            Assert.Equal(2, await Count());
            Assert.DoesNotContain("speak", inner.Calls);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-4")]
        public async Task Nothing_plays_by_itself_even_when_quiet_hours_end()
        {
            await Send("POST", "/v1/speak", Speak("wait for me"));
            probe.Clock = probe.Clock.AddHours(6);   // well past the end of the window
            await Send("GET", "/v1/status");
            await Send("GET", "/v1/inbox");
            Assert.DoesNotContain("speak", inner.Calls);
            Assert.Equal(1, await Count());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-5")]
        public async Task Any_item_can_be_played_during_quiet_hours_and_then_leaves_the_inbox()
        {
            var id = InboxId(await Send("POST", "/v1/speak", Speak("play me")));
            Assert.Equal(200, (await Send("POST", "/v1/inbox/" + id + "/play")).Status);
            Assert.Equal("play me", inner.LastSpeak!.Text);
            Assert.Equal(0, await Count());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-6")]
        public async Task Skipping_quiet_hours_lets_reads_play_and_ends_by_itself()
        {
            Assert.Equal(200, (await Send("POST", "/v1/quiet/skip")).Status);
            var r = await Send("POST", "/v1/speak", Speak("now"));
            Assert.DoesNotContain("queued", r.Json);
            Assert.Equal("now", inner.LastSpeak!.Text);

            // The skip is visible in the policy, and ends by itself once the quiet window is over.
            Assert.Contains("\"quietSkippedUntil\":\"", (await Send("GET", "/v1/policy")).Json);
            probe.Clock = probe.Clock.AddHours(2);
            Assert.DoesNotContain("\"quietSkippedUntil\":\"", (await Send("GET", "/v1/policy")).Json);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-6")]
        public async Task Resuming_quiet_hours_queues_reads_again()
        {
            await Send("POST", "/v1/quiet/skip");
            await Send("POST", "/v1/quiet/resume");
            Assert.Contains("queued", (await Send("POST", "/v1/speak", Speak("again"))).Json);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-7")]
        public async Task Items_stay_until_played_or_dismissed_however_long_they_wait()
        {
            await Send("POST", "/v1/speak", Speak("old"));
            probe.Clock = probe.Clock.AddDays(30);
            Assert.Equal(1, await Count());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-7")]
        public void Expiry_is_optional_and_off_by_default()
        {
            var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var inbox = new QuietInbox(null, null, () => now);
            inbox.Add("s", "old");
            now = now.AddDays(365);
            Assert.Equal(0, inbox.ExpireOlderThan(null));
            Assert.Equal(1, inbox.Count);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-8")]
        public async Task The_user_can_dismiss_one_or_all_and_a_sender_can_remove_its_own_item()
        {
            var a = InboxId(await Send("POST", "/v1/speak", Speak("a")));
            await Send("POST", "/v1/speak", Speak("b"));
            await Send("POST", "/v1/speak", Speak("c"));
            Assert.Equal(200, (await Send("DELETE", "/v1/inbox/" + a)).Status);
            Assert.Equal(2, await Count());
            Assert.Equal(200, (await Send("POST", "/v1/inbox/clear")).Status);
            Assert.Equal(0, await Count());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-9")]
        public async Task The_caller_is_told_plainly_it_was_queued_and_gets_an_id()
        {
            var r = await Send("POST", "/v1/speak", Speak("hello"));
            Assert.Equal(202, r.Status);
            Assert.Contains("\"decision\":\"queued\"", r.Json);
            Assert.False(string.IsNullOrEmpty(InboxId(r)));
            Assert.DoesNotContain("\"error\"", r.Json);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-10")]
        public void The_inbox_is_saved_so_it_survives_a_restart()
        {
            var now = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
            IReadOnlyList<InboxItem>? saved = null;
            var before = new QuietInbox(null, items => saved = items, () => now);
            before.Add("s", "first");
            now = now.AddMinutes(1);
            before.Add("s", "second");

            var after = new QuietInbox(saved);   // "restart": load what was saved
            Assert.Equal(new[] { "first", "second" }, after.Items.Select(i => i.Text));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-10")]
        public void The_inbox_is_capped_by_dropping_the_oldest()
        {
            var now = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
            var inbox = new QuietInbox(null, null, () => now, 200);
            for (int i = 1; i <= 205; i++) { now = now.AddSeconds(1); inbox.Add("s", "t" + i); }
            Assert.Equal(200, inbox.Count);
            Assert.Equal("t6", inbox.Items[0].Text);
            Assert.Equal("t205", inbox.Items[^1].Text);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-11")]
        public void The_user_is_told_once_when_back_after_quiet_hours_and_never_during_them()
        {
            var here = TimeSpan.FromSeconds(1);
            var away = TimeSpan.FromMinutes(10);
            var n = new InboxNotifier();
            Assert.False(n.ShouldNotify(3, quietHoursNow: true, here));
            Assert.False(n.ShouldNotify(3, false, away));
            Assert.True(n.ShouldNotify(3, false, here));
            Assert.False(n.ShouldNotify(3, false, here));
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-13")]
        public async Task Outside_quiet_hours_nothing_is_queued()
        {
            policy = new ReadPolicy();
            var r = await Send("POST", "/v1/speak", Speak("normal"));
            Assert.DoesNotContain("queued", r.Json);
            Assert.Equal("normal", inner.LastSpeak!.Text);
            Assert.Equal(0, await Count());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "QI-13")]
        public async Task Switching_agent_reading_off_still_denies_and_does_not_queue()
        {
            policy = policy with { Enabled = false };
            var r = await Send("POST", "/v1/speak", SpeakAsAgent("no"));
            Assert.Contains("denied", r.Json);
            Assert.Equal(0, await Count());
        }
    }
}
