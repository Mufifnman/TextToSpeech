using TextToSpeech.Api;
using TextToSpeech.Api.Arbitration;
using Xunit;

namespace TextToSpeech.Api.Tests
{
    public class QuietInboxStoreTests
    {
        private DateTimeOffset now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        private QuietInbox Make(int max = 200, List<IReadOnlyList<InboxItem>>? saves = null) =>
            new(null, saves == null ? null : saves.Add, () => now, max);

        [Fact]
        public void Items_are_kept_oldest_first_with_who_sent_them()
        {
            var inbox = Make();
            inbox.Add("Claude A", "one", "a1", app: "Claude", window: "tab 1");
            now = now.AddMinutes(1);
            inbox.Add("API", "two");
            var items = inbox.Items;
            Assert.Equal(new[] { "one", "two" }, items.Select(i => i.Text));
            Assert.Equal("Claude", items[0].App);
            Assert.Equal("tab 1", items[0].Window);
            Assert.Equal("a1", items[0].AgentId);
        }

        [Fact]
        public void Blank_source_becomes_API()
        {
            Assert.Equal("API", Make().Add("  ", "x").Source);
        }

        [Fact]
        public void Remove_and_clear_work_and_report_what_they_did()
        {
            var inbox = Make();
            var a = inbox.Add("s", "a");
            inbox.Add("s", "b");
            Assert.True(inbox.Remove(a.Id));
            Assert.False(inbox.Remove(a.Id));
            Assert.Equal(1, inbox.Clear());
            Assert.Equal(0, inbox.Count);
        }

        [Fact]
        public void The_cap_drops_the_oldest()
        {
            var inbox = Make(max: 3);
            for (int i = 1; i <= 5; i++) { now = now.AddSeconds(1); inbox.Add("s", "t" + i); }
            Assert.Equal(new[] { "t3", "t4", "t5" }, inbox.Items.Select(i => i.Text));
        }

        [Fact]
        public void Nothing_expires_unless_asked()
        {
            var inbox = Make();
            inbox.Add("s", "old");
            now = now.AddDays(30);
            Assert.Equal(0, inbox.ExpireOlderThan(null));
            Assert.Equal(1, inbox.Count);
            Assert.Equal(1, inbox.ExpireOlderThan(TimeSpan.FromDays(1)));
            Assert.Equal(0, inbox.Count);
        }

        [Fact]
        public void Every_change_is_saved_and_a_failing_save_loses_nothing()
        {
            var saves = new List<IReadOnlyList<InboxItem>>();
            var inbox = Make(saves: saves);
            var a = inbox.Add("s", "a");
            inbox.Remove(a.Id);
            Assert.Equal(new[] { 1, 0 }, saves.Select(s => s.Count));

            var broken = new QuietInbox(null, _ => throw new IOException("disk full"), () => now);
            broken.Add("s", "kept");
            Assert.Equal(1, broken.Count);
        }

        [Fact]
        public void A_saved_list_is_loaded_back_in_order()
        {
            var first = new InboxItem("b", "s", "later", now.AddMinutes(1));
            var second = new InboxItem("a", "s", "earlier", now);
            var inbox = new QuietInbox(new[] { first, second });
            Assert.Equal(new[] { "earlier", "later" }, inbox.Items.Select(i => i.Text));
        }

        [Fact]
        public void The_saved_form_survives_a_json_round_trip_including_pauses()
        {
            var item = new InboxItem("x1", "Claude", "Pick one", now, "ag", new[] { new PauseRequest("p1", "Which?", 3) }, true, true, "Claude", "tab");
            var json = System.Text.Json.JsonSerializer.Serialize(new[] { item });
            var back = System.Text.Json.JsonSerializer.Deserialize<InboxItem[]>(json)!.Single();
            Assert.Equal("p1", back.Pauses!.Single().Id);
            Assert.Equal("tab", back.Window);
            Assert.True(back.ExpectsReply);
        }
    }

    public class InboxNotifierTests
    {
        private static readonly TimeSpan Here = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan Away = TimeSpan.FromMinutes(10);

        [Fact]
        public void Pings_once_when_the_user_returns_after_quiet_hours()
        {
            var n = new InboxNotifier();
            Assert.False(n.ShouldNotify(3, quietHoursNow: true, Here));
            Assert.False(n.ShouldNotify(3, false, Away));
            Assert.True(n.ShouldNotify(3, false, Here));
            Assert.False(n.ShouldNotify(3, false, Here));   // already told about these
        }

        [Fact]
        public void Stays_silent_during_quiet_hours_and_when_the_inbox_is_empty()
        {
            var n = new InboxNotifier();
            Assert.False(n.ShouldNotify(2, true, Here));
            Assert.False(n.ShouldNotify(0, false, Here));
        }

        [Fact]
        public void More_items_ping_again_after_the_user_was_away()
        {
            var n = new InboxNotifier();
            Assert.True(n.ShouldNotify(1, false, Here));
            Assert.False(n.ShouldNotify(2, false, Here));   // user is right here: no new ping
            Assert.False(n.ShouldNotify(2, false, Away));
            Assert.True(n.ShouldNotify(2, false, Here));
        }
    }

    public class QuietHoursInboxHostTests
    {
        private readonly FakeHost inner = new();
        private readonly FakeProbe probe = new();
        private readonly ArbitratedHost host;
        private ReadPolicy policy;

        public QuietHoursInboxHostTests()
        {
            // A quiet window around "now" in local time, whatever time zone the machine is in.
            var local = probe.Clock.ToLocalTime().DateTime;
            policy = new ReadPolicy
            {
                QuietFrom = local.AddHours(-1).ToString("HH:mm"),
                QuietTo = local.AddHours(1).ToString("HH:mm"),
            };
            host = new ArbitratedHost(inner, probe, () => policy, () => false);
        }

        private static SpeakRequest Agent(string text = "hi") =>
            new(text, null, null, null, null, null, null, null, new AgentRef("a1", "Claude A", null, "tab 1", null));

        private static SpeakRequest Plain(string text = "hi") => new(text, "script", "queue", null, null, null, null, null);

        [Fact]
        public async Task An_agent_read_in_quiet_hours_is_queued_not_denied_and_not_played()
        {
            var r = await host.SpeakAsync(Agent("hello"));
            Assert.Equal("queued", r.Decision);
            Assert.False(string.IsNullOrEmpty(r.InboxId));
            Assert.Empty(inner.Calls);
            var inbox = await host.GetInboxAsync();
            Assert.Equal("hello", inbox.Items.Single().Text);
            Assert.Equal("Claude A", inbox.Items.Single().Source);
            Assert.Equal("tab 1", inbox.Items.Single().Window);
        }

        [Fact]
        public async Task A_plain_api_read_in_quiet_hours_is_queued_too()
        {
            var r = await host.SpeakAsync(Plain("note"));
            Assert.Equal("queued", r.Decision);
            Assert.Empty(inner.Calls);
            Assert.Equal("script", (await host.GetInboxAsync()).Items.Single().Source);
        }

        [Fact]
        public async Task Outside_quiet_hours_nothing_is_queued()
        {
            policy = new ReadPolicy();
            var r = await host.SpeakAsync(Plain());
            Assert.Null(r.Decision);
            Assert.Equal(0, (await host.GetInboxAsync()).Count);
        }

        [Fact]
        public async Task Switched_off_still_denies_instead_of_queueing()
        {
            policy = policy with { Enabled = false };
            var r = await host.SpeakAsync(Agent());
            Assert.Equal("denied", r.Decision);
            Assert.Equal(0, (await host.GetInboxAsync()).Count);
        }

        [Fact]
        public async Task Playing_an_item_reads_it_and_removes_it_even_during_quiet_hours()
        {
            var id = (await host.SpeakAsync(Agent("later"))).InboxId!;
            var played = await host.PlayInboxAsync(id);
            Assert.Equal(1, played.Played);
            Assert.Equal("later", inner.LastSpeak!.Text);
            Assert.Equal(0, played.Inbox.Count);
        }

        [Fact]
        public async Task Play_all_reads_everything_oldest_first()
        {
            await host.SpeakAsync(Plain("one"));
            probe.Clock = probe.Clock.AddSeconds(5);
            await host.SpeakAsync(Plain("two"));
            var played = await host.PlayInboxAsync(null);
            Assert.Equal(2, played.Played);
            Assert.Equal(2, inner.Calls.Count);
            Assert.Equal("two", inner.LastSpeak!.Text);
        }

        [Fact]
        public async Task Removing_an_unknown_id_is_not_found()
        {
            var ex = await Assert.ThrowsAsync<ApiException>(() => host.RemoveInboxAsync("nope"));
            Assert.Equal(404, ex.HttpStatus);
        }

        [Fact]
        public async Task Skip_quiet_hours_lets_reads_through_until_resumed()
        {
            var skipped = await host.SkipQuietHoursAsync();
            Assert.NotNull(skipped.QuietSkippedUntil);
            var r = await host.SpeakAsync(Plain("now"));
            Assert.Null(r.Decision);
            Assert.Equal("now", inner.LastSpeak!.Text);

            var resumed = await host.ResumeQuietHoursAsync();
            Assert.Null(resumed.QuietSkippedUntil);
            Assert.Equal("queued", (await host.SpeakAsync(Plain("again"))).Decision);
        }

        [Fact]
        public async Task Skip_ends_by_itself_when_the_quiet_window_is_over()
        {
            await host.SkipQuietHoursAsync();
            probe.Clock = probe.Clock.AddHours(2);   // past the end of the window
            Assert.False(host.QuietSkipped);
        }

        [Fact]
        public async Task Skip_without_quiet_hours_set_is_a_bad_request()
        {
            policy = new ReadPolicy();
            var ex = await Assert.ThrowsAsync<ApiException>(() => host.SkipQuietHoursAsync());
            Assert.Equal(400, ex.HttpStatus);
        }

        [Fact]
        public void Next_quiet_end_is_today_or_tomorrow()
        {
            var p = new ReadPolicy { QuietFrom = "22:00", QuietTo = "07:00" };
            Assert.Equal(new DateTime(2026, 1, 2, 7, 0, 0), PolicyEvaluator.NextQuietEnd(p, new DateTime(2026, 1, 1, 23, 0, 0)));
            Assert.Equal(new DateTime(2026, 1, 1, 7, 0, 0), PolicyEvaluator.NextQuietEnd(p, new DateTime(2026, 1, 1, 3, 0, 0)));
            Assert.Null(PolicyEvaluator.NextQuietEnd(new ReadPolicy(), new DateTime(2026, 1, 1)));
        }
    }

    public class InboxRouteTests
    {
        private readonly ApiRouter router;
        private readonly FakeProbe probe = new();

        public InboxRouteTests()
        {
            var local = probe.Clock.ToLocalTime().DateTime;
            var policy = new ReadPolicy { QuietFrom = local.AddHours(-1).ToString("HH:mm"), QuietTo = local.AddHours(1).ToString("HH:mm") };
            router = new ApiRouter(new ArbitratedHost(new FakeHost(), probe, () => policy, () => false), new ApiSecurity(Req.Token, Req.Port));
        }

        private Task<ApiResponse> Send(string method, string path, string? body = null) => router.HandleAsync(Req.Make(method, path, body));

        [Fact]
        public async Task Speak_in_quiet_hours_answers_queued_with_an_inbox_id_and_the_item_can_be_listed_and_removed()
        {
            var speak = await Send("POST", "/v1/speak", "{\"text\":\"hello\"}");
            Assert.Equal(202, speak.Status);
            Assert.Contains("\"decision\":\"queued\"", speak.Json);
            Assert.Contains("\"inboxId\":\"", speak.Json);

            var list = await Send("GET", "/v1/inbox");
            Assert.Contains("\"count\":1", list.Json);
            Assert.Contains("hello", list.Json);

            string id = System.Text.RegularExpressions.Regex.Match(speak.Json, "\"inboxId\":\"([^\"]+)\"").Groups[1].Value;
            Assert.Equal(200, (await Send("DELETE", "/v1/inbox/" + id)).Status);
            Assert.Equal(404, (await Send("DELETE", "/v1/inbox/" + id)).Status);
        }

        [Fact]
        public async Task Clear_and_play_and_quiet_routes_exist_with_the_right_methods()
        {
            await Send("POST", "/v1/speak", "{\"text\":\"a\"}");
            Assert.Equal(405, (await Send("GET", "/v1/inbox/clear")).Status);
            Assert.Equal(200, (await Send("POST", "/v1/inbox/play")).Status);
            await Send("POST", "/v1/speak", "{\"text\":\"b\"}");
            Assert.Equal(200, (await Send("POST", "/v1/inbox/clear")).Status);
            Assert.Equal(200, (await Send("POST", "/v1/quiet/skip")).Status);
            Assert.Equal(200, (await Send("POST", "/v1/quiet/resume")).Status);
            Assert.Equal(404, (await Send("POST", "/v1/quiet/other")).Status);
        }
    }
}
