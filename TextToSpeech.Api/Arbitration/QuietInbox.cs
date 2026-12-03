namespace TextToSpeech.Api.Arbitration
{
    /// <summary>
    /// One read that arrived while reading was not allowed (quiet hours) and is kept for the user to play later.
    /// Everything needed to read it later is stored with it, so the queue can be saved to disk and survive a restart.
    /// </summary>
    /// <param name="Source">Who sent it (an agent's label, or "API" for a caller that gave no agent).</param>
    /// <param name="AgentId">The sending agent's id (the window or conversation), null for a plain API caller.</param>
    /// <param name="App">The program it came from (stored now so grouping by app can come later without a data change; null when the caller did not say).</param>
    /// <param name="Window">The window or session within that program (the agent's title hint, else its label).</param>
    public sealed record InboxItem(string Id, string Source, string Text, DateTimeOffset Added, string? AgentId = null,
        IReadOnlyList<PauseRequest>? Pauses = null, bool? PlayAll = null, bool? ExpectsReply = null,
        string? App = null, string? Window = null);

    /// <summary>
    /// The read-later inbox: reads kept instead of dropped during quiet hours. Oldest first. Items stay until played or
    /// dismissed; expiry is optional (<see cref="ExpireOlderThan"/>, off unless the app asks). Pure logic, call on the
    /// UI thread. Saving is delegated through <c>persist</c>, called after every change.
    /// </summary>
    public sealed class QuietInbox
    {
        public const int DefaultMaxItems = 200;

        private readonly List<InboxItem> items;
        private readonly Action<IReadOnlyList<InboxItem>>? persist;
        private readonly Func<DateTimeOffset> clock;
        private readonly int maxItems;

        public QuietInbox(IEnumerable<InboxItem>? initial = null, Action<IReadOnlyList<InboxItem>>? persist = null,
            Func<DateTimeOffset>? clock = null, int maxItems = DefaultMaxItems)
        {
            this.persist = persist;
            this.clock = clock ?? (() => DateTimeOffset.UtcNow);
            this.maxItems = Math.Max(1, maxItems);
            items = (initial ?? Array.Empty<InboxItem>()).OrderBy(i => i.Added).ToList();
            TrimToCap();
        }

        /// <summary>Raised after any change (add, remove, clear, expire), on the caller's thread.</summary>
        public event Action? Changed;

        public int Count => items.Count;

        public IReadOnlyList<InboxItem> Items => items.ToList();

        public InboxItem Add(string source, string text, string? agentId = null, IReadOnlyList<PauseRequest>? pauses = null,
            bool? playAll = null, bool? expectsReply = null, string? app = null, string? window = null)
        {
            var item = new InboxItem(NewId(), string.IsNullOrWhiteSpace(source) ? "API" : source.Trim(), text, clock(), agentId, pauses, playAll, expectsReply, app, window);
            items.Add(item);
            TrimToCap();
            Notify();
            return item;
        }

        public InboxItem? Get(string id) => items.FirstOrDefault(i => i.Id == id);

        /// <summary>Takes an item out (played or dismissed). False when there is no such item.</summary>
        public bool Remove(string id)
        {
            int n = items.RemoveAll(i => i.Id == id);
            if (n > 0) Notify();
            return n > 0;
        }

        public int Clear()
        {
            int n = items.Count;
            if (n > 0)
            {
                items.Clear();
                Notify();
            }
            return n;
        }

        /// <summary>Drops items older than this. Null (the default setting) keeps everything. Returns how many were dropped.</summary>
        public int ExpireOlderThan(TimeSpan? age)
        {
            if (age == null)
            {
                return 0;
            }
            var now = clock();
            int n = items.RemoveAll(i => now - i.Added > age.Value);
            if (n > 0) Notify();
            return n;
        }

        private void TrimToCap()
        {
            while (items.Count > maxItems)
            {
                items.RemoveAt(0); // the oldest goes first
            }
        }

        private void Notify()
        {
            try { persist?.Invoke(items.ToList()); }
            catch (Exception) { /* a failed save must never lose the queue in memory or break the API */ }
            Changed?.Invoke();
        }

        private static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 8);
    }

    /// <summary>
    /// Decides when to ping "N reads waiting": once quiet hours are over, the first time the user is back at the
    /// keyboard after being away. Pure; the app supplies the idle time (time since the last key or mouse input).
    /// </summary>
    public sealed class InboxNotifier
    {
        /// <summary>Idle at least this long counts as "away".</summary>
        public static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(2);

        /// <summary>Input this recent counts as "back".</summary>
        public static readonly TimeSpan BackWithin = TimeSpan.FromSeconds(5);

        private bool away = true;     // start as away: the first input after start-up with items waiting pings
        private int notifiedCount;

        /// <summary>True when the app should ping and show a notice now. Call every second or two.</summary>
        public bool ShouldNotify(int waiting, bool quietHoursNow, TimeSpan idle)
        {
            if (waiting == 0)
            {
                notifiedCount = 0;
                return false;
            }
            if (idle >= AwayAfter)
            {
                away = true;
            }
            if (quietHoursNow || waiting == notifiedCount)
            {
                return false;
            }
            if (away && idle <= BackWithin)
            {
                away = false;
                notifiedCount = waiting;
                return true;
            }
            return false;
        }
    }
}
