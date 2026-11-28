using TextToSpeech.Core.Reading;

namespace TextToSpeech.Api
{
    /// <summary>Something happened that listeners (the SSE stream) may want to know about.</summary>
    public sealed record HostEvent(string Type, string? SessionId, string? Detail);

    /// <summary>
    /// Implements the API on top of the app's <see cref="ReadingController"/>. API text goes into the same
    /// reading list as typed and pasted text, tagged with the session id (<see cref="Sentence.Owner"/>), so
    /// the window, hotkeys and API all see one reading state. <see cref="SessionStore"/> holds the handoff
    /// rules; this class keeps it in step with the list.
    ///
    /// Every method must be called on the UI thread (the controller and document are single threaded).
    /// Methods are synchronous inside and return completed tasks so the router stays async-friendly.
    /// </summary>
    public sealed class ReadingHost : IReadingHost
    {
        private readonly ReadingController reading;
        private readonly IAppControl app;
        private readonly SessionStore store;
        private readonly ReadingDocument doc;

        // Taken while the reader was on this session's text and playing: Release should carry on reading it.
        private readonly HashSet<string> resumeOnRelease = new();

        // Sessions whose caller asked for the answers (expectsReply), and the answers nobody has taken yet.
        private const int MaxReplies = 50;
        private static readonly TimeSpan ReplyLifetime = TimeSpan.FromHours(4);
        private readonly HashSet<string> replyExpecting = new();
        private readonly List<ReplyDto> replies = new();
        private long replySeq;

        // ---- prewarm hints (a caller says what it is about to ask us to read) ----
        private sealed class Hint
        {
            public required IReadOnlyList<string> Texts { get; init; }
            public DateTimeOffset Expires { get; init; }
            public bool Confirmed { get; set; }
        }

        /// <summary>A hint nobody reads is dropped after this long, so nothing lingers.</summary>
        public static readonly TimeSpan HintLife = TimeSpan.FromMinutes(2);

        /// <summary>Only the first sentences of a hint are prepared, which keeps the work and memory small.</summary>
        public const int MaxHintSentences = 8;

        /// <summary>Only the start of a hint's text is looked at (a hint is for the next few sentences).</summary>
        public const int MaxHintChars = 5000;

        /// <summary>At most this many callers have a hint at once; a new caller beyond that pushes out the one that expires first.</summary>
        public const int MaxHintCallers = 8;

        private readonly Func<DateTimeOffset> now;
        private readonly Dictionary<string, Hint> hints = new();
        private int hintsSent, hintsConfirmed, hintsReplaced, hintsCancelled, hintsTimedOut;

        public ReadingHost(ReadingController reading, IAppControl app, SessionStore? store = null, Func<DateTimeOffset>? now = null)
        {
            this.now = now ?? (() => DateTimeOffset.UtcNow);
            this.reading = reading;
            this.app = app;
            this.store = store ?? new SessionStore();
            doc = reading.Document;

            reading.StateChanged += () => Raise("state");
            reading.SentenceStarting += () => Raise("sentence", doc.CurrentOwner);
            reading.Finished += () => Raise("finished");
            reading.Notice += message => Raise("notice", null, message);
            reading.Cleared += OnCleared;
            reading.PauseReached += () => Raise("paused-at-pause", reading.PausedAt?.Owner, reading.PausedAt?.Point.Label);
        }

        /// <summary>Raised on the UI thread.</summary>
        public event Action<HostEvent>? Event;

        private void Raise(string type, string? session = null, string? detail = null) =>
            Event?.Invoke(new HostEvent(type, session, detail));

        private void OnCleared()
        {
            hintsCancelled += hints.Values.Count(h => !h.Confirmed);
            hints.Clear();   // the reading list was cleared, which also drops prepared audio
            foreach (var closed in store.CloseHandoffs("cleared"))
            {
                resumeOnRelease.Remove(closed.HandoffId);
                Raise("handoff-expired", closed.Session.Id, "cleared");
            }
            foreach (var s in store.Sessions.ToList())
            {
                store.Remove(s.Id);
            }
            replyExpecting.Clear();
        }

        /// <summary>Call every few seconds (and it runs before each API call): restores text whose lease ran out.</summary>
        public void Tick()
        {
            foreach (var expired in store.ExpireLeases())
            {
                resumeOnRelease.Remove(expired.HandoffId);
                // Original remainder goes back where it was, paused: a hung client must not start the app talking.
                Restore(expired.Session);
                Raise("handoff-expired", expired.Session.Id, expired.Reason);
            }
            store.Prune(id => doc.OwnerSentenceCount(id) > 0);
            replyExpecting.RemoveWhere(id => doc.OwnerSentenceCount(id) == 0);

            var current = now();
            foreach (var (key, hint) in hints.Where(h => h.Value.Expires <= current).ToList())
            {
                hints.Remove(key);
                if (!hint.Confirmed) hintsTimedOut++;
                reading.PrewarmHint(key, Array.Empty<string>());
            }
        }

        // ---------- prewarm hints ----------

        private static string HintKey(string? agentId) => string.IsNullOrWhiteSpace(agentId) ? "default" : agentId!;

        /// <summary>The sentences exactly as they would be handed to the speech engine if this text were read.</summary>
        private IReadOnlyList<string> SpokenSentences(string text)
        {
            var scratch = new ReadingDocument();
            scratch.AppendMarkdown(text, app.MarkdownEnabled, null);
            return scratch.Sentences.Select(s => s.SpokenText).ToList();
        }

        public Task<PrewarmResponse> PrewarmAsync(PrewarmRequest request)
        {
            Tick();
            string text = request.ApplyFilters == true ? app.ApplyFilters(request.Text!) : request.Text!;
            bool cut = text.Length > MaxHintChars;
            var sentences = SpokenSentences(cut ? text.Substring(0, MaxHintChars) : text);
            if (cut && sentences.Count > 1)
            {
                sentences = sentences.Take(sentences.Count - 1).ToList();   // the last one may have been cut in the middle
            }
            var texts = sentences.Take(MaxHintSentences).ToList();
            if (texts.Count == 0)
            {
                throw ApiException.BadRequest("There is no speakable text in the request.", "no_speakable_text");
            }
            string key = HintKey(request.Agent?.Id);
            if (hints.TryGetValue(key, out var old) && !old.Confirmed) hintsReplaced++;   // replaced by this newer hint
            if (!hints.ContainsKey(key) && hints.Count >= MaxHintCallers)
            {
                // Too many callers: the hint that would expire first goes (used ones before active ones).
                var (evictKey, evicted) = hints.OrderByDescending(h => h.Value.Confirmed).ThenBy(h => h.Value.Expires).First();
                hints.Remove(evictKey);
                if (!evicted.Confirmed) hintsCancelled++;
                reading.PrewarmHint(evictKey, Array.Empty<string>());
            }
            hints[key] = new Hint { Texts = texts, Expires = now() + HintLife };
            hintsSent++;
            reading.PrewarmHint(key, texts);
            return Task.FromResult(PrewarmSnapshot());
        }

        public Task<PrewarmResponse> CancelPrewarmAsync(CancelPrewarmRequest request)
        {
            Tick();
            string key = HintKey(request.Agent?.Id);
            if (hints.Remove(key, out var hint))
            {
                if (!hint.Confirmed) hintsCancelled++;
                reading.PrewarmHint(key, Array.Empty<string>());
            }
            return Task.FromResult(PrewarmSnapshot());
        }

        public Task<PrewarmResponse> GetPrewarmAsync()
        {
            Tick();
            return Task.FromResult(PrewarmSnapshot());
        }

        private PrewarmResponse PrewarmSnapshot()
        {
            var current = now();
            var list = hints.Select(h => new PrewarmHintDto(h.Key, h.Value.Confirmed ? "used" : "active", h.Value.Texts.Count,
                Math.Max(0, (int)(h.Value.Expires - current).TotalSeconds))).ToList();
            var audio = reading.LookAheadStats;
            return new PrewarmResponse(list, new PrewarmStatsDto(hintsSent, hintsConfirmed, hintsReplaced, hintsCancelled, hintsTimedOut,
                audio?.DemandsReady ?? 0, audio?.DemandsRunning ?? 0, audio?.DemandsFresh ?? 0, audio?.GuessesUsed ?? 0, audio?.GuessesWasted ?? 0));
        }

        /// <summary>
        /// The real read arrived for a caller that sent a hint: confirmed when it starts with the hinted sentences
        /// (the prepared audio is then used), otherwise the hint is replaced by this final version and its audio dropped.
        /// Sentences the hint and the final text share are still reused either way.
        /// </summary>
        private void ResolveHint(string? agentId, string finalText)
        {
            string key = HintKey(agentId);
            if (!hints.TryGetValue(key, out var hint) || hint.Confirmed) return;

            var spoken = SpokenSentences(finalText);
            bool matches = spoken.Count >= hint.Texts.Count && hint.Texts.Select((t, i) => spoken[i] == t).All(same => same);
            if (matches)
            {
                hint.Confirmed = true;
                hintsConfirmed++;
            }
            else
            {
                // Replaced by the final version: prepare its sentences instead (any shared with the old hint are reused),
                // and keep the record only so the leftovers are cleared when it times out.
                hintsReplaced++;
                var finalSentences = spoken.Take(MaxHintSentences).ToList();
                hints[key] = new Hint { Texts = finalSentences, Expires = now() + HintLife, Confirmed = true };
                reading.PrewarmHint(key, finalSentences);
            }
        }

        /// <summary>Sources (client names) of sessions whose remainder is currently taken.</summary>
        public IReadOnlyList<string> OpenHandoffSources =>
            store.Sessions.Where(s => s.State == SessionState.HandedOff).Select(s => s.Source).ToList();

        /// <summary>The "Take it back" button: restores every taken remainder as it was.</summary>
        public void ReleaseAllHandoffs()
        {
            foreach (var s in store.Sessions.Where(x => x.State == SessionState.HandedOff).ToList())
            {
                ReleaseAsync(s.Id, new ReleaseRequest(null)).GetAwaiter().GetResult();
            }
        }

        // ---------- status ----------

        public StatusDto Snapshot()
        {
            VoiceDto? voice = reading.Voice is { } v ? new VoiceDto(v.Id, v.DisplayName, v.EngineName, v.IsNeural) : null;
            return new StatusDto(State(), voice, app.Rate, app.Volume, ActiveSession(), QueuedSessions(), app.Window, ApiRouter.ApiVersion,
                PausedAtStatus(), PauseList(), reading.PlayAll, ReplyWaitingStatus());
        }

        /// <summary>Set while reading waits at a question whose caller asked for the answer: the app can offer a reply box.</summary>
        private ReplyWaitingDto? ReplyWaitingStatus()
        {
            var at = reading.PausedAt;
            if (at?.Owner == null || !replyExpecting.Contains(at.Owner))
            {
                return null;
            }
            var all = doc.Pauses(at.Owner, pendingOnly: false);
            int index = all.ToList().FindIndex(x => x.Sentence.Pause?.Id == at.Point.Id && x.Sentence.Owner == at.Owner);
            return new ReplyWaitingDto(at.Owner, SourceOf(at.Owner), at.Point.Id, at.Point.Label, Math.Max(index, 0) + 1, all.Count);
        }

        private string SourceOf(string sessionId) => store.Sessions.FirstOrDefault(x => x.Id == sessionId)?.Source ?? "api";

        private PausedAtDto? PausedAtStatus()
        {
            var at = reading.PausedAt;
            if (at == null)
            {
                return null;
            }
            var all = doc.Pauses(at.Owner, pendingOnly: false);
            int index = all.ToList().FindIndex(x => x.Sentence.Pause == at.Point);
            return new PausedAtDto(at.Owner ?? "ui", at.Point.Id, at.Point.Label, index + 1, all.Count);
        }

        private IReadOnlyList<PauseDto> PauseList()
        {
            var result = new List<PauseDto>();
            foreach (var (_, sentence) in doc.Pauses(null, pendingOnly: false))
            {
                var p = sentence.Pause!;
                string state = p.Answered ? "answered" : reading.PausedAt?.Point == p ? "waiting" : "pending";
                result.Add(new PauseDto(sentence.Owner ?? "ui", p.Id, p.Label, state));
                if (result.Count >= 100) break;
            }
            return result;
        }

        private string State()
        {
            if (reading.PausedAt != null) return "paused_at_pause";
            if (reading.IsPlaying) return "speaking";
            if (!doc.IsAtEnd) return "paused";
            return store.Sessions.Any(s => s.State == SessionState.HandedOff) ? "handed_off" : "idle";
        }

        private SessionSummary? ActiveSession()
        {
            var sentence = doc.CurrentSentence;
            if (sentence == null)
            {
                return null;
            }
            string? owner = sentence.Owner;
            if (owner == null || !TryGet(owner, out var record))
            {
                return new SessionSummary("ui", "ui", 0, new PositionDto(doc.Position.Sentence, doc.Position.Word, 0), doc.Count, Fraction(doc.Position.Sentence, doc.Count));
            }
            var split = doc.PeekOwner(owner);
            int full = split.ReadText.Length + split.Remainder.Length;
            return new SessionSummary(record!.Id, record.Source, record.Revision,
                new PositionDto(SessionSentenceIndex(owner, split.FirstIndex), split.Word, split.CharOffset),
                doc.OwnerSentenceCount(owner), full == 0 ? 0 : (double)split.CharOffset / full);
        }

        /// <summary>The other sessions with unread text after the one being read, in reading order. Window text is "ui".</summary>
        private IReadOnlyList<QueuedSession> QueuedSessions()
        {
            var result = new List<QueuedSession>();
            string? activeKey = doc.CurrentSentence == null ? null : doc.CurrentSentence.Owner ?? "ui";
            for (int i = doc.Position.Sentence + 1; i < doc.Count; i++)
            {
                string? owner = doc.Sentences[i].Owner;
                string key = owner ?? "ui";
                if (key == activeKey || result.Any(q => q.Id == key))
                {
                    continue;
                }
                var record = owner != null && TryGet(owner, out var r) ? r : null;
                result.Add(new QueuedSession(key, record?.Source ?? "ui", owner == null ? CountUi() : doc.OwnerSentenceCount(owner)));
            }
            return result;
        }

        private int CountUi() => doc.Sentences.Count(s => s.Owner == null);

        private static double Fraction(int part, int whole) => whole == 0 ? 0 : (double)part / whole;

        private bool TryGet(string id, out SessionRecord? record)
        {
            record = store.Sessions.FirstOrDefault(s => s.Id == id);
            return record != null;
        }

        /// <summary>Index of a document sentence among its owner's sentences (0 when the document index is -1).</summary>
        private int SessionSentenceIndex(string owner, int documentIndex)
        {
            if (documentIndex < 0) return doc.OwnerSentenceCount(owner);
            int n = 0;
            for (int i = 0; i < documentIndex && i < doc.Count; i++)
            {
                if (doc.Sentences[i].Owner == owner) n++;
            }
            return n;
        }

        public Task<StatusDto> GetStatusAsync()
        {
            Tick();
            return Task.FromResult(Snapshot());
        }

        // ---------- speaking ----------

        public Task<SpeakResponse> SpeakAsync(SpeakRequest request)
        {
            Tick();
            var mode = SpeakModes.Parse(request.Mode);
            bool hadUnread = !doc.IsAtEnd;

            if (mode == SpeakMode.IfIdle && (reading.IsPlaying || hadUnread))
            {
                return Task.FromResult(new SpeakResponse("", 0, State(), 0, true));
            }

            if (request.ApplyFilters == true && request.Pauses is { Count: > 0 })
            {
                throw ApiException.BadRequest("Filters change the text, so pause offsets would point at the wrong place. Leave applyFilters off when marking pauses.", "pauses_with_filters");
            }
            string text = request.ApplyFilters == true ? app.ApplyFilters(request.Text!) : request.Text!;
            var specs = new List<PauseSpec>();
            if (request.Pauses != null)
            {
                foreach (var p in request.Pauses)
                {
                    specs.Add(new PauseSpec(string.IsNullOrWhiteSpace(p.Id) ? "m" + (specs.Count + 1) : p.Id!, p.Label, p.At ?? text.Length));
                }
            }
            if (request.ExpectsReply == true && specs.Count == 0)
            {
                throw ApiException.BadRequest("expectsReply needs pauses: the reply answers one of them.", "reply_needs_pause");
            }
            ResolveHint(request.Agent?.Id, text);
            var session = store.Create(request.Source ?? "api", text);

            bool wasPlaying = reading.IsPlaying;
            int added;
            int queuePosition = 0;
            if (mode == SpeakMode.Interrupt)
            {
                if (wasPlaying)
                {
                    reading.Pause(); // keeps the word, so the interrupted text is not lost
                }
                added = doc.InsertMarkdownAt(doc.Position.Sentence, text, app.MarkdownEnabled, specs, owner: session.Id);
            }
            else
            {
                queuePosition = hadUnread ? SessionsAhead() : 0;
                added = doc.AppendMarkdown(text, app.MarkdownEnabled, specs, owner: session.Id);
            }

            if (added == 0)
            {
                store.Remove(session.Id);
                if (mode == SpeakMode.Interrupt && wasPlaying) reading.Play();
                throw ApiException.BadRequest("There is no speakable text in the request.", "no_speakable_text");
            }
            store.SyncText(session.Id, doc.OwnerText(session.Id), 0);
            if (request.ExpectsReply == true)
            {
                replyExpecting.Add(session.Id);
            }
            if (specs.Count > 0)
            {
                // Each new set of pause points starts with pausing on (unless the request or the setting says play all).
                reading.PlayAll = request.PlayAll ?? app.PlayAllByDefault;
            }

            // queue: only start when nothing was waiting (a paused list stays paused). interrupt: always speak now.
            if (mode == SpeakMode.Interrupt || !hadUnread)
            {
                reading.Play();
            }
            if (request.Popup != false)
            {
                app.ShowPopup(session.Source);
            }
            Raise("session-added", session.Id);
            return Task.FromResult(new SpeakResponse(session.Id, session.Revision, State(), queuePosition, false));
        }

        /// <summary>How many sessions will be read before one appended now: the one being read plus those already queued.</summary>
        private int SessionsAhead() => (doc.CurrentSentence != null ? 1 : 0) + QueuedSessions().Count;

        public Task<StatusDto> ControlAsync(string action)
        {
            Tick();
            switch (action)
            {
                case "pause":
                case "stop":
                    reading.Pause();
                    break;
                case "resume":
                    reading.Play();
                    break;
                case "next":
                    if (!reading.ContinueFromPause())
                    {
                        throw ApiException.Conflict("not_paused_at_pause", "Reading is not waiting at a pause point.");
                    }
                    break;
                case "toggle":
                    reading.TogglePlayPause();
                    break;
                case "skip":
                    reading.Skip();
                    break;
                case "back":
                    reading.Rewind();
                    break;
                case "clear":
                    reading.Clear();
                    break;
                default:
                    throw ApiException.BadRequest("Unknown action.");
            }
            return Task.FromResult(Snapshot());
        }

        public Task<StatusDto> JumpAsync(JumpRequest request)
        {
            Tick();
            int global = request.Sentence;
            if (!string.IsNullOrEmpty(request.SessionId))
            {
                global = -1;
                int n = 0;
                for (int i = 0; i < doc.Count; i++)
                {
                    if (doc.Sentences[i].Owner == request.SessionId && n++ == request.Sentence)
                    {
                        global = i;
                        break;
                    }
                }
            }
            if (global < 0 || global >= doc.Count)
            {
                throw ApiException.BadRequest("That sentence does not exist.", "bad_position");
            }
            reading.JumpTo(global, request.Word);
            return Task.FromResult(Snapshot());
        }

        public Task<StatusDto> AnsweredAsync(string pauseId, string? sessionId)
        {
            Tick();
            foreach (var (_, sentence) in doc.Pauses(sessionId, pendingOnly: true))
            {
                if (sentence.Pause!.Id == pauseId)
                {
                    reading.MarkAnswered(sentence.Pause);
                    Raise("pause-answered", sentence.Owner, pauseId);
                    return Task.FromResult(Snapshot());
                }
            }
            throw ApiException.NotFound($"No unanswered pause point '{pauseId}'.", "no_such_pause");
        }

        // ---------- replies ----------

        public Task<ReplyDto> SubmitReplyAsync(ReplyRequest request)
        {
            Tick();
            string text = request.Text?.Trim() ?? "";
            if (text.Length == 0)
            {
                throw ApiException.BadRequest("text is required.");
            }

            string owner;
            PausePoint point;
            if (!string.IsNullOrEmpty(request.PauseId))
            {
                var matches = new List<Sentence>();
                foreach (var (_, sentence) in doc.Pauses(request.SessionId, pendingOnly: true))
                {
                    if (sentence.Pause!.Id == request.PauseId && sentence.Owner != null && replyExpecting.Contains(sentence.Owner))
                    {
                        matches.Add(sentence);
                    }
                }
                if (matches.Count == 0)
                {
                    throw ApiException.NotFound($"No unanswered question '{request.PauseId}' whose caller expects a reply.", "no_such_pause");
                }
                if (matches.Select(m => m.Owner).Distinct().Count() > 1)
                {
                    throw ApiException.Conflict("ambiguous_pause", $"Several sessions have an unanswered '{request.PauseId}'; give sessionId.");
                }
                owner = matches[0].Owner!;
                point = matches[0].Pause!;
            }
            else
            {
                var at = reading.PausedAt;
                if (at?.Owner == null || !replyExpecting.Contains(at.Owner))
                {
                    throw ApiException.Conflict("no_reply_expected", "No caller is waiting for a reply right now.");
                }
                owner = at.Owner;
                point = at.Point;
            }

            var reply = new ReplyDto(++replySeq, owner, SourceOf(owner), point.Id, point.Label, text, DateTimeOffset.UtcNow);
            replies.Add(reply);
            if (replies.Count > MaxReplies)
            {
                replies.RemoveAt(0);
            }
            reading.MarkAnswered(point);   // the answer is given: reading carries on with the next question
            Raise("reply", owner, point.Id);
            Raise("pause-answered", owner, point.Id);
            return Task.FromResult(reply);
        }

        private void DropOldReplies() => replies.RemoveAll(r => DateTimeOffset.UtcNow - r.At > ReplyLifetime);

        private bool Matches(ReplyDto r, string? source, string? sessionId) =>
            (source == null || r.Source == source) && (sessionId == null || r.SessionId == sessionId);

        /// <summary>True when a reply for this source or session is waiting to be taken (does not remove it).</summary>
        public bool HasReplies(string? source, string? sessionId)
        {
            DropOldReplies();
            return replies.Any(r => Matches(r, source, sessionId));
        }

        public Task<RepliesResponse> GetRepliesAsync()
        {
            DropOldReplies();
            return Task.FromResult(new RepliesResponse(replies.ToList()));
        }

        public Task<RepliesResponse> TakeRepliesAsync(TakeRepliesRequest request)
        {
            DropOldReplies();
            var taken = replies.Where(r => Matches(r, request.Source, request.SessionId)).ToList();
            foreach (var r in taken)
            {
                replies.Remove(r);
            }
            return Task.FromResult(new RepliesResponse(taken));
        }

        // ---------- voice, speed, volume ----------

        public Task<IReadOnlyList<VoiceDto>> GetVoicesAsync() => Task.FromResult(app.ListVoices());

        public Task<StatusDto> SetVoiceAsync(string voiceId)
        {
            if (!app.TrySetVoice(voiceId))
            {
                throw ApiException.NotFound($"No voice '{voiceId}'.", "no_such_voice");
            }
            return Task.FromResult(Snapshot());
        }

        public Task<StatusDto> SetRateAsync(int rate)
        {
            app.SetRate(rate);
            return Task.FromResult(Snapshot());
        }

        public Task<StatusDto> SetVolumeAsync(int volume)
        {
            app.SetVolume(volume);
            return Task.FromResult(Snapshot());
        }

        // ---------- sessions: peek, take, replace, release, patch ----------

        private string Resolve(string sessionId)
        {
            if (sessionId == "current")
            {
                return doc.CurrentOwner ?? throw ApiException.NotFound("The sentence being read is not an API session.", "no_current_session");
            }
            return sessionId;
        }

        public Task<PeekResponse> PeekAsync(string sessionId)
        {
            Tick();
            string id = Resolve(sessionId);
            var s = store.Get(id);
            if (s.State == SessionState.HandedOff)
            {
                return Task.FromResult(new PeekResponse(id, s.Revision, "handed_off", s.ReadText, s.Remainder, PositionOf(s, -1, 0)));
            }
            if (doc.OwnerSentenceCount(id) == 0)
            {
                throw ApiException.NotFound("That session is no longer in the reading list.", "session_gone");
            }
            var split = doc.PeekOwner(id);
            store.SyncText(id, split.ReadText + split.Remainder, split.CharOffset);
            return Task.FromResult(new PeekResponse(id, s.Revision, State(), split.ReadText, split.Remainder,
                new PositionDto(SessionSentenceIndex(id, split.FirstIndex), split.Word, split.CharOffset)));
        }

        private static PositionDto PositionOf(SessionRecord s, int sentence, int word) => new(Math.Max(sentence, 0), word, s.ReadChars);

        public Task<TakeResponse> TakeAsync(string sessionId, TakeRequest request)
        {
            Tick();
            string id = Resolve(sessionId);
            var s = store.Get(id);
            if (s.State == SessionState.HandedOff)
            {
                throw ApiException.Conflict("already_taken", "The remainder of this session is already taken.");
            }
            if (request.IfRevision.HasValue && request.IfRevision.Value != s.Revision)
            {
                throw ApiException.Conflict("revision_mismatch", $"Session is at revision {s.Revision}, not {request.IfRevision.Value}.");
            }
            if (doc.OwnerSentenceCount(id) == 0)
            {
                throw ApiException.NotFound("That session is no longer in the reading list.", "session_gone");
            }

            bool fromSentence = request.From == "sentence";
            bool onIt = doc.CurrentOwner == id;
            bool wasPlaying = reading.IsPlaying;
            if (onIt && wasPlaying)
            {
                reading.Pause(); // stops speech and keeps the word, so the split lands on it
            }

            var peek = doc.PeekOwner(id, fromSentence);
            if (peek.Remainder.Length == 0)
            {
                if (onIt && wasPlaying) reading.Play();
                throw ApiException.Conflict("nothing_to_take", "Everything in this session has already been read.");
            }

            var split = doc.TakeOwnerRemainder(id, fromSentence);
            store.SyncText(id, split.ReadText + split.Remainder, split.CharOffset);
            var taken = store.Take(id, split.CharOffset, request.LeaseSeconds, request.IfRevision);
            if (onIt && wasPlaying)
            {
                resumeOnRelease.Add(taken.Handoff.Id);
            }

            // Other queued text keeps playing.
            if (onIt && wasPlaying && !doc.IsAtEnd)
            {
                reading.Play();
            }
            Raise("handoff-taken", id);
            return Task.FromResult(new TakeResponse(taken.Handoff.Id, id, s.Revision, taken.ReadText, taken.Remainder,
                new PositionDto(SessionSentenceIndex(id, split.FirstIndex), split.Word, split.CharOffset), taken.Handoff.LeaseExpiresAt));
        }

        public Task<StatusDto> ReplaceAsync(string sessionId, ReplaceRequest request)
        {
            Tick();
            string id = Resolve(sessionId);
            var s = store.Replace(id, request.HandoffId!, request.Text!, request.StartAt ?? 0);
            resumeOnRelease.Remove(request.HandoffId!);

            // Only the part from startAt on goes back into the list.
            int index = request.Placement == "end" ? doc.Count : FrontIndex();
            string remainder = s.Remainder;
            if (remainder.Length > 0)
            {
                doc.InsertAt(index, remainder, owner: id);
                if (request.AutoResume != false && !reading.IsPlaying)
                {
                    reading.Play();
                }
            }
            Raise("handoff-returned", id);
            return Task.FromResult(Snapshot());
        }

        public Task<StatusDto> ReleaseAsync(string sessionId, ReleaseRequest request)
        {
            Tick();
            string id = Resolve(sessionId);
            var s = store.Get(id);
            string? handoffId = request.HandoffId ?? s.Handoff?.Id;
            if (handoffId == null)
            {
                throw ApiException.Conflict("not_taken", "This session is not handed off.");
            }
            store.Release(id, handoffId);
            bool resume = resumeOnRelease.Remove(handoffId);
            Restore(s);
            if (resume && !reading.IsPlaying)
            {
                reading.Play();
            }
            Raise("handoff-released", id);
            return Task.FromResult(Snapshot());
        }

        public Task<StatusDto> PatchAsync(string sessionId, PatchRequest request)
        {
            Tick();
            string id = Resolve(sessionId);
            var s = store.Get(id);
            if (s.State == SessionState.HandedOff)
            {
                throw ApiException.Conflict("already_taken", "The remainder of this session is taken; return or release it first.");
            }
            if (request.IfRevision.HasValue && request.IfRevision.Value != s.Revision)
            {
                throw ApiException.Conflict("revision_mismatch", $"Session is at revision {s.Revision}, not {request.IfRevision.Value}.");
            }
            if (doc.OwnerSentenceCount(id) == 0)
            {
                throw ApiException.NotFound("That session is no longer in the reading list.", "session_gone");
            }

            // Find the sentence the offset falls in (the change starts at that sentence's start).
            var mine = new List<(int Index, int Start)>();
            int offset = 0;
            for (int i = 0; i < doc.Count; i++)
            {
                if (doc.Sentences[i].Owner == id)
                {
                    mine.Add((i, offset));
                    offset += doc.Sentences[i].Text.Length + 1;
                }
            }
            string full = doc.OwnerText(id);
            int from = request.FromOffset!.Value;
            if (from > full.Length)
            {
                throw ApiException.BadRequest("fromOffset is past the end of the text.", "bad_offset");
            }
            var target = mine.Last(m => m.Start <= from);

            // Speech is playing this session's sentence: only later sentences may change without stopping it.
            bool speakingHere = reading.IsPlaying && doc.CurrentOwner == id;
            int earliest = speakingHere ? doc.Position.Sentence + 1 : doc.Position.Sentence;
            if (target.Index < earliest)
            {
                throw ApiException.Conflict("too_late", "That part has already been read (or is being read right now).");
            }

            doc.RemoveOwnerFrom(id, target.Index);
            if (request.Text!.Length > 0)
            {
                doc.InsertAt(target.Index, request.Text, owner: id);
            }
            var split = doc.PeekOwner(id);
            store.Revise(id, doc.OwnerText(id), split.CharOffset);
            Raise("session-patched", id);
            return Task.FromResult(Snapshot());
        }

        // ---------- helpers ----------

        /// <summary>Where text that should be read next goes: after the sentence being spoken, or at the reader when paused.</summary>
        private int FrontIndex() => reading.IsPlaying ? Math.Min(doc.Position.Sentence + 1, doc.Count) : doc.Position.Sentence;

        /// <summary>Puts a session's unread remainder back into the list (where "next" is), not starting to speak.</summary>
        private void Restore(SessionRecord s)
        {
            string remainder = s.Remainder;
            if (remainder.Length > 0)
            {
                doc.InsertAt(FrontIndex(), remainder, owner: s.Id);
            }
        }
    }
}
