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
        public void A_failing_save_loses_nothing()
        {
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
        public async Task Agent_and_plain_reads_in_quiet_hours_are_queued_with_who_sent_them_and_not_played()
        {
            var r = await host.SpeakAsync(Agent("hello"));
            Assert.Equal("queued", r.Decision);
            Assert.False(string.IsNullOrEmpty(r.InboxId));
            probe.Clock = probe.Clock.AddSeconds(1);
            Assert.Equal("queued", (await host.SpeakAsync(Plain("note"))).Decision);
            Assert.Empty(inner.Calls);

            var items = (await host.GetInboxAsync()).Items;
            Assert.Equal(new[] { "hello", "note" }, items.Select(i => i.Text));
            Assert.Equal("Claude A", items[0].Source);
            Assert.Equal("tab 1", items[0].Window);
            Assert.Equal("script", items[1].Source);
        }

        [Fact]
        public async Task Removing_an_unknown_id_is_not_found()
        {
            var ex = await Assert.ThrowsAsync<ApiException>(() => host.RemoveInboxAsync("nope"));
            Assert.Equal("not_found", ex.Code);
            Assert.Equal(404, ex.HttpStatus);
        }

        [Fact]
        public async Task Skip_without_quiet_hours_set_is_a_bad_request()
        {
            policy = new ReadPolicy();
            var ex = await Assert.ThrowsAsync<ApiException>(() => host.SkipQuietHoursAsync());
            Assert.Equal("no_quiet_hours", ex.Code);
            Assert.Equal(400, ex.HttpStatus);
        }
    }
}
