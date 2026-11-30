using TextToSpeech.Api.Arbitration;
using TextToSpeech.Api.Tests.Goals;
using Xunit;

// Quiet-hours boundaries and odd settings (implementation tier): the exact minute quiet hours start and end, windows that
// cross midnight, malformed times, and "skip" at the edges.
namespace TextToSpeech.Api.Tests.Adversarial
{
    public class QuietHoursBoundaryTests
    {
        private static ReadPolicy Quiet(string? from, string? to) => new() { QuietFrom = from, QuietTo = to };
        private static TimeSpan T(int h, int m = 0, int s = 0) => new(h, m, s);

        [Theory]
        // same-day window 09:00 to 17:00: start inclusive, end exclusive
        [InlineData("09:00", "17:00", 8, 59, 59, false)]
        [InlineData("09:00", "17:00", 9, 0, 0, true)]
        [InlineData("09:00", "17:00", 16, 59, 59, true)]
        [InlineData("09:00", "17:00", 17, 0, 0, false)]
        // crossing midnight 22:00 to 07:00
        [InlineData("22:00", "07:00", 21, 59, 59, false)]
        [InlineData("22:00", "07:00", 22, 0, 0, true)]
        [InlineData("22:00", "07:00", 23, 59, 59, true)]
        [InlineData("22:00", "07:00", 0, 0, 0, true)]
        [InlineData("22:00", "07:00", 6, 59, 59, true)]
        [InlineData("22:00", "07:00", 7, 0, 0, false)]
        [InlineData("22:00", "07:00", 12, 0, 0, false)]
        // a window that ends exactly at midnight
        [InlineData("20:00", "00:00", 23, 59, 59, true)]
        [InlineData("20:00", "00:00", 0, 0, 0, false)]
        // a window that starts at midnight
        [InlineData("00:00", "06:00", 0, 0, 0, true)]
        [InlineData("00:00", "06:00", 6, 0, 0, false)]
        // single-digit hour is accepted
        [InlineData("7:30", "8:30", 8, 0, 0, true)]
        public void The_window_starts_on_its_first_minute_and_ends_before_its_last(string from, string to, int h, int m, int s, bool quiet)
        {
            Assert.Equal(quiet, PolicyEvaluator.InQuietHours(Quiet(from, to), T(h, m, s)));
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("22:00", null)]
        [InlineData(null, "07:00")]
        [InlineData("", "")]
        [InlineData("22:00", "22:00")]   // empty window, not "all day"
        [InlineData("25:00", "07:00")]
        [InlineData("22:60", "07:00")]
        [InlineData("-01:00", "07:00")]
        [InlineData("10pm", "7am")]
        [InlineData("22", "07")]
        [InlineData("22:00:00", "07:00:00")]
        [InlineData("garbage", "07:00")]
        [InlineData("24:00", "07:00")]
        public void A_missing_or_malformed_window_never_counts_as_quiet(string? from, string? to)
        {
            for (int h = 0; h < 24; h++)
            {
                Assert.False(PolicyEvaluator.InQuietHours(Quiet(from, to), T(h)));
            }
            Assert.Null(PolicyEvaluator.NextQuietEnd(Quiet(from, to), new DateTime(2026, 6, 1, 12, 0, 0)));
        }

        [Theory]
        [InlineData(" 22:00 ", " 07:00 ", 23, true)]
        public void Surrounding_spaces_are_tolerated(string from, string to, int h, bool quiet) =>
            Assert.Equal(quiet, PolicyEvaluator.InQuietHours(Quiet(from, to), T(h)));

        [Theory]
        [InlineData("22:00", "07:00", 23, 0, "2026-06-02 07:00")]   // tonight's window ends tomorrow morning
        [InlineData("22:00", "07:00", 3, 0, "2026-06-01 07:00")]    // after midnight: ends this morning
        [InlineData("22:00", "07:00", 7, 0, "2026-06-02 07:00")]    // exactly at the end: the next end is tomorrow
        [InlineData("09:00", "17:00", 10, 0, "2026-06-01 17:00")]
        public void The_next_end_of_quiet_hours_is_always_in_the_future(string from, string to, int h, int m, string expected)
        {
            var now = new DateTime(2026, 6, 1, h, m, 0);
            var end = PolicyEvaluator.NextQuietEnd(Quiet(from, to), now);
            Assert.Equal(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), end);
            Assert.True(end > now);
        }

        [Fact]
        public void Every_reason_shows_times_in_twelve_hour_form()
        {
            var d = PolicyEvaluator.Evaluate(Quiet("22:00", "07:00"), new PolicyContext(true, T(23), DateTimeOffset.UnixEpoch, null));
            Assert.Contains("10:00 PM", d.Reasons[0]);
            Assert.Contains("7:00 AM", d.Reasons[0]);
            Assert.DoesNotContain("22:00", d.Reasons[0]);
        }

        [Fact]
        public async Task A_read_arriving_one_second_before_the_end_is_kept_and_one_at_the_end_is_played()
        {
            var rig = new FullStackRig();
            var local = rig.Probe.Clock.ToLocalTime();
            var end = local.AddHours(1);
            rig.Policy = rig.Policy with { QuietFrom = local.AddHours(-1).ToString("HH:mm"), QuietTo = end.ToString("HH:mm") };

            // to the exact minute the window ends, minus one second
            var endMinute = new DateTimeOffset(end.Year, end.Month, end.Day, end.Hour, end.Minute, 0, end.Offset);
            rig.Probe.Clock = endMinute.AddSeconds(-1);
            var before = FullStackRig.Json(await rig.Send("POST", "/v1/speak", new { text = "just before" }));
            Assert.Equal("queued", before.GetProperty("decision").GetString());

            rig.Probe.Clock = endMinute;
            await rig.Send("POST", "/v1/speak", new { text = "on the minute" });
            Assert.Equal(new[] { "on the minute" }, rig.Spoken);
        }

        [Fact]
        public async Task Mute_can_only_be_lengthened_by_an_agent_never_shortened()
        {
            var rig = new FullStackRig();
            await rig.Send("POST", "/v1/policy/mute", new { minutes = 120 });
            var after = FullStackRig.Json(await rig.Send("POST", "/v1/policy/mute", new { minutes = 1 }));
            var until = DateTimeOffset.Parse(after.GetProperty("mutedUntil").GetString()!);
            Assert.Equal(rig.Probe.Clock.AddMinutes(120), until);
        }
    }
}
