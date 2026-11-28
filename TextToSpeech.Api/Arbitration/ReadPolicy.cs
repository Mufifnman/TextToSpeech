using System.Globalization;

namespace TextToSpeech.Api.Arbitration
{
    /// <summary>
    /// The user's rules for whether agents may read aloud at all. Lives in the app settings; agents can read it
    /// (and ask for a mute) but cannot loosen it.
    /// </summary>
    public sealed record ReadPolicy
    {
        /// <summary>Master switch. False: nothing from agents is spoken.</summary>
        public bool Enabled { get; init; } = true;

        /// <summary>What the plugin's Stop hook does when no environment variable says otherwise: off, announce or reply.</summary>
        public string AutoRead { get; init; } = "off";

        /// <summary>Only read while headphones or a headset are the audio output. Unknown counts as "no".</summary>
        public bool RequireHeadphones { get; init; }

        /// <summary>Quiet hours as "HH:mm" (local time). Both must be set; the range may cross midnight.</summary>
        public string? QuietFrom { get; init; }
        public string? QuietTo { get; init; }

        /// <summary>What switching to a window with waiting text does: off, next (read it as soon as the current turn ends) or now (interrupt).</summary>
        public string FocusMode { get; init; } = "next";

        /// <summary>Bring the reading agent's window to the front when its turn starts. Off by default (acts on the user's screen).</summary>
        public bool BringToFront { get; init; }

        /// <summary>Waiting text older than this many minutes is dropped. 0 turns auto-expire off. Default 240 (4 hours).</summary>
        public int PendingExpiryMinutes { get; init; } = 240;

        /// <summary>The user submitting a prompt in an agent's window drops that agent's waiting text (it is old by then).</summary>
        public bool ExpireOnPrompt { get; init; } = true;

        /// <summary>Waiting reads kept per agent; the oldest are dropped past this.</summary>
        public int MaxPendingPerAgent { get; init; } = 5;
    }

    /// <summary>What the policy is judged against right now.</summary>
    /// <param name="QuietSkipped">The user chose "skip quiet hours for now": quiet hours do not apply until it is undone.</param>
    public sealed record PolicyContext(bool? HeadphonesConnected, TimeSpan TimeOfDay, DateTimeOffset Now, DateTimeOffset? MutedUntil, bool QuietSkipped = false);

    public sealed record PolicyDecision(bool MayRead, IReadOnlyList<string> Reasons)
    {
        /// <summary>Quiet hours are one of the reasons (such reads are kept in the inbox instead of dropped).</summary>
        public bool QuietHours { get; init; }
    }

    public static class PolicyEvaluator
    {
        public static PolicyDecision Evaluate(ReadPolicy policy, PolicyContext ctx)
        {
            var why = new List<string>();
            if (!policy.Enabled)
            {
                why.Add("Reading is switched off in settings.");
            }
            if (ctx.MutedUntil.HasValue && ctx.MutedUntil.Value > ctx.Now)
            {
                why.Add("Muted until " + Clock(ctx.MutedUntil.Value.ToLocalTime().TimeOfDay) + ".");
            }
            if (policy.RequireHeadphones && ctx.HeadphonesConnected != true)
            {
                why.Add(ctx.HeadphonesConnected == null
                    ? "Headphones are required and the app cannot tell what the audio output is."
                    : "Headphones are required and the audio output is not headphones.");
            }
            bool quiet = !ctx.QuietSkipped && InQuietHours(policy, ctx.TimeOfDay);
            if (quiet)
            {
                why.Add(TryParse(policy.QuietFrom, out var qf) && TryParse(policy.QuietTo, out var qt)
                    ? "Quiet hours (" + Clock(qf) + " to " + Clock(qt) + ")."
                    : "Quiet hours.");
            }
            return new PolicyDecision(why.Count == 0, why) { QuietHours = quiet };
        }

        /// <summary>A time of day for people: 12-hour with AM or PM ("10:00 PM"). 24-hour times are never shown.</summary>
        public static string Clock(TimeSpan t) =>
            DateTime.Today.Add(t).ToString("h:mm tt", CultureInfo.InvariantCulture);

        public static bool InQuietHours(ReadPolicy policy, TimeSpan t)
        {
            if (!TryParse(policy.QuietFrom, out var from) || !TryParse(policy.QuietTo, out var to) || from == to)
            {
                return false;
            }
            return from < to ? t >= from && t < to : t >= from || t < to;
        }

        /// <summary>
        /// The next time quiet hours end after <paramref name="localNow"/> (local time), or null when quiet hours are not set.
        /// Used to make "skip quiet hours for now" last until the current quiet window is over.
        /// </summary>
        public static DateTime? NextQuietEnd(ReadPolicy policy, DateTime localNow)
        {
            if (!TryParse(policy.QuietFrom, out var from) || !TryParse(policy.QuietTo, out var to) || from == to)
            {
                return null;
            }
            var end = localNow.Date + to;
            return end > localNow ? end : end.AddDays(1);
        }

        private static bool TryParse(string? s, out TimeSpan value)
        {
            value = default;
            return !string.IsNullOrWhiteSpace(s)
                && TimeSpan.TryParseExact(s.Trim(), new[] { "h\\:mm", "hh\\:mm" }, CultureInfo.InvariantCulture, out value)
                && value >= TimeSpan.Zero && value < TimeSpan.FromHours(24);
        }
    }
}
