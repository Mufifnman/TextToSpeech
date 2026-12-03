namespace TextToSpeech.Api.Arbitration
{
    /// <summary>
    /// Sits in front of the reading host. Requests without an agent pass straight through (the window, hotkeys and
    /// plain API clients behave as before); requests with an agent are checked against the <see cref="ReadPolicy"/>
    /// and take turns through <see cref="ReadArbiter"/>. Call on the UI thread.
    /// </summary>
    /// <summary>What travels with waiting text through the arbiter: the pause points of the request.</summary>
    internal sealed record SpeakExtras(IReadOnlyList<PauseRequest>? Pauses, bool? PlayAll, bool? ExpectsReply = null);

    public sealed class ArbitratedHost : IReadingHost, IArbiterHost, IInboxHost
    {
        private readonly IReadingHost inner;
        private readonly IEnvironmentProbe probe;
        private readonly Func<ReadPolicy> policy;
        private readonly ReadArbiter arbiter;
        private DateTimeOffset? mutedUntil;
        private SpeakResponse? lastSpoken;
        private string? lastFocusSeen;
        private string? frontedFor;
        private DateTimeOffset? quietSkippedUntil;

        // Hints do not take part in turn taking: they only prepare audio.
        public Task<PrewarmResponse> PrewarmAsync(PrewarmRequest request) => inner.PrewarmAsync(request);
        public Task<PrewarmResponse> CancelPrewarmAsync(CancelPrewarmRequest request) => inner.CancelPrewarmAsync(request);
        public Task<PrewarmResponse> GetPrewarmAsync() => inner.GetPrewarmAsync();

        /// <summary>Reads kept during quiet hours. Give it a saved list and a save callback to survive restarts.</summary>
        public QuietInbox Inbox { get; }

        /// <summary>True while "skip quiet hours for now" is on.</summary>
        public bool QuietSkipped => quietSkippedUntil.HasValue && quietSkippedUntil.Value > probe.Now;

        public ArbitratedHost(IReadingHost inner, IEnvironmentProbe probe, Func<ReadPolicy> policy, Func<bool>? isBusy = null, QuietInbox? inbox = null)
        {
            Inbox = inbox ?? new QuietInbox(clock: () => probe.Now);
            this.inner = inner;
            this.probe = probe;
            this.policy = policy;
            arbiter = new ReadArbiter(isBusy ?? (() => DefaultBusy()), (a, text, mode) => SpeakFor(a, text, mode, null), () => probe.Now,
                () => policy().PendingExpiryMinutes > 0 ? TimeSpan.FromMinutes(policy().PendingExpiryMinutes) : null, SpeakFor);
        }

        public ReadArbiter Arbiter => arbiter;

        /// <summary>Quiet hours apply right now (set, inside the window, and not skipped).</summary>
        public bool QuietHoursNow => PolicyEvaluator.Evaluate(policy(), Context()).QuietHours;

        private bool DefaultBusy()
        {
            string state = inner.GetStatusAsync().GetAwaiter().GetResult().State;
            return state == "speaking" || state == "paused" || state == "paused_at_pause";
        }

        private void SpeakFor(AgentRecord agent, string text, string mode, object? extra)
        {
            // Waiting text can come due long after it was accepted (headphones unplugged, quiet hours began, muted):
            // the rules are checked again at the moment of speaking.
            if (!PolicyEvaluator.Evaluate(policy(), Context()).MayRead)
            {
                lastSpoken = new SpeakResponse("", 0, "idle", 0, true);
                return;
            }
            var extras = extra as SpeakExtras;
            lastSpoken = inner.SpeakAsync(new SpeakRequest(text, agent.Label, mode, null, null, null, null, null,
                Agent: new AgentRef(agent.Id, agent.Label, null, null, null), Pauses: extras?.Pauses, PlayAll: extras?.PlayAll,
                ExpectsReply: extras?.ExpectsReply)).GetAwaiter().GetResult();
            if (frontedFor != agent.Id)
            {
                frontedFor = agent.Id;
                if (policy().BringToFront && agent.Pid is int pid)
                {
                    probe.BringToFront(pid);
                }
            }
        }

        /// <summary>Call when the reading list has run dry (the host's "finished" event).</summary>
        public void OnReadingFinished()
        {
            frontedFor = null;
            arbiter.OnReadingFinished();
        }

        /// <summary>Call every second or so: notices when the user switches to another agent's window.</summary>
        public void Poll()
        {
            var fg = probe.ForegroundWindow();
            if (fg == null)
            {
                return;
            }
            string? id = FocusMatcher.Match(arbiter.Agents, fg.Value.Pid, fg.Value.Title, probe.IsAncestor);
            if (id != null && id != lastFocusSeen)
            {
                arbiter.NotifyFocus(id, policy().FocusMode);
            }
            lastFocusSeen = id; // a window that is not an agent resets this, so coming back counts as a switch
        }

        // ---------- policy ----------

        private PolicyContext Context() =>
            new(probe.HeadphonesConnected(), probe.Now.ToLocalTime().TimeOfDay, probe.Now, mutedUntil, QuietSkipped);

        public Task<PolicyResponse> GetPolicyAsync() => Task.FromResult(PolicySnapshot());

        private PolicyResponse PolicySnapshot()
        {
            var ctx = Context();
            var d = PolicyEvaluator.Evaluate(policy(), ctx);
            return new PolicyResponse(d.MayRead, d.Reasons, policy(), ctx.HeadphonesConnected,
                mutedUntil > probe.Now ? mutedUntil!.Value.ToString("o") : null,
                QuietSkipped ? quietSkippedUntil!.Value.ToString("o") : null);
        }

        public Task<PolicyResponse> MuteAsync(int minutes)
        {
            if (minutes < 1 || minutes > 720)
            {
                throw ApiException.BadRequest("minutes must be between 1 and 720.");
            }
            var until = probe.Now.AddMinutes(minutes);
            if (mutedUntil == null || until > mutedUntil) mutedUntil = until; // never shortens an existing mute
            return Task.FromResult(PolicySnapshot());
        }

        // ---------- agents ----------

        public Task<ArbiterStatus> RegisterAsync(AgentRef agent)
        {
            arbiter.Upsert(agent);
            return Task.FromResult(Snapshot());
        }

        public Task<ArbiterStatus> UnregisterAsync(string agentId)
        {
            arbiter.Remove(agentId);
            return Task.FromResult(Snapshot());
        }

        public Task<ArbiterStatus> FocusAsync(AgentRef agent)
        {
            arbiter.Upsert(agent);
            lastFocusSeen = agent.Id;
            arbiter.NotifyFocus(agent.Id, policy().FocusMode);
            return Task.FromResult(Snapshot());
        }

        public Task<ArbiterStatus> PromptAsync(AgentRef agent)
        {
            arbiter.Upsert(agent);
            if (policy().ExpireOnPrompt)
            {
                arbiter.ClearPending(agent.Id); // the user is typing here now: whatever was waiting is old
            }
            lastFocusSeen = agent.Id;
            arbiter.NotifyFocus(agent.Id, policy().FocusMode);
            return Task.FromResult(Snapshot());
        }

        public Task<ArbiterStatus> GetArbiterAsync() => Task.FromResult(Snapshot());

        private ArbiterStatus Snapshot()
        {
            var waiting = arbiter.WaitingOrder().Select(a => a.Id).ToList();
            var agents = arbiter.Agents.Select(a => new AgentDto(a.Id, a.Label, a.Priority, a.Id == arbiter.HolderId,
                a.Id == arbiter.FocusedAgentId, a.Pending.Count, waiting.IndexOf(a.Id) + 1)).ToList();
            return new ArbiterStatus(agents, arbiter.HolderId, arbiter.FocusedAgentId, PolicySnapshot());
        }

        // ---------- speaking ----------

        public Task<SpeakResponse> SpeakAsync(SpeakRequest request)
        {
            var ctx = Context();
            var decision = PolicyEvaluator.Evaluate(policy(), ctx);
            if (request.Agent == null)
            {
                // A plain API caller has no agent rules, but quiet hours still apply: its text is kept, not played.
                return decision.QuietHours && policy().Enabled && !string.IsNullOrWhiteSpace(request.Text)
                    ? Task.FromResult(Queue(request, decision))
                    : inner.SpeakAsync(request);
            }
            if (!decision.MayRead)
            {
                arbiter.Upsert(request.Agent);
                if (decision.QuietHours && policy().Enabled && !string.IsNullOrWhiteSpace(request.Text))
                {
                    return Task.FromResult(Queue(request, decision));
                }
                return Task.FromResult(new SpeakResponse("", 0, "idle", 0, true, "denied", string.Join(" ", decision.Reasons)));
            }
            lastSpoken = null;
            var extras = request.Pauses != null || request.PlayAll != null || request.ExpectsReply != null
                ? new SpeakExtras(request.Pauses, request.PlayAll, request.ExpectsReply)
                : null;
            var result = arbiter.Submit(request.Agent, request.Text!, SpeakModes.ToWire(SpeakModes.Parse(request.Mode)), policy().MaxPendingPerAgent, extras);
            switch (result.Outcome)
            {
                case SubmitOutcome.Speaking:
                    var spoken = lastSpoken ?? new SpeakResponse("", 0, "idle", 0, false);
                    return Task.FromResult(spoken with { Decision = spoken.Skipped ? "skipped" : "speaking", Reason = result.Reason });
                case SubmitOutcome.Skipped:
                    return Task.FromResult(new SpeakResponse("", 0, "speaking", 0, true, "skipped", result.Reason, result.HeldBy));
                default:
                    return Task.FromResult(new SpeakResponse("", 0, "waiting", result.Position, false, "waiting", result.Reason, result.HeldBy));
            }
        }

        // ---------- inbox ----------

        private SpeakResponse Queue(SpeakRequest request, PolicyDecision decision)
        {
            var agent = request.Agent;
            var item = Inbox.Add(agent?.Label ?? request.Source ?? "API", request.Text!, agent?.Id, request.Pauses, request.PlayAll,
                request.ExpectsReply, null, agent?.TitleHint ?? agent?.Label);
            return new SpeakResponse("", 0, "idle", 0, false, "queued",
                "Quiet hours: kept in the inbox, not played. " + string.Join(" ", decision.Reasons), null, item.Id);
        }

        private InboxResponse InboxSnapshot()
        {
            Inbox.ExpireOlderThan(InboxExpiry?.Invoke());
            var items = Inbox.Items.Select(i => new InboxItemDto(i.Id, i.Source, i.Text, i.Added, i.AgentId, i.App, i.Window)).ToList();
            return new InboxResponse(items, items.Count);
        }

        /// <summary>How long items stay before they expire; null (the default) keeps them until played or dismissed.</summary>
        public Func<TimeSpan?>? InboxExpiry { get; set; }

        public Task<InboxResponse> GetInboxAsync() => Task.FromResult(InboxSnapshot());

        public Task<InboxResponse> RemoveInboxAsync(string id)
        {
            if (!Inbox.Remove(id))
            {
                throw ApiException.NotFound("No inbox item with that id.");
            }
            return Task.FromResult(InboxSnapshot());
        }

        public Task<InboxResponse> ClearInboxAsync()
        {
            Inbox.Clear();
            return Task.FromResult(InboxSnapshot());
        }

        public Task<InboxPlayResponse> PlayInboxAsync(string? id)
        {
            // The user asked for these, so quiet hours and the other reading rules do not apply.
            var chosen = id == null ? Inbox.Items : (Inbox.Get(id) is InboxItem one ? new[] { one } : throw ApiException.NotFound("No inbox item with that id."));
            foreach (var item in chosen)
            {
                inner.SpeakAsync(new SpeakRequest(item.Text, item.Source, "queue", null, null, null, null, null,
                    Agent: item.AgentId == null ? null : new AgentRef(item.AgentId, item.Source, null, null, null),
                    Pauses: item.Pauses, PlayAll: item.PlayAll, ExpectsReply: item.ExpectsReply)).GetAwaiter().GetResult();
                Inbox.Remove(item.Id);
            }
            return Task.FromResult(new InboxPlayResponse(chosen.Count(), InboxSnapshot()));
        }

        public Task<PolicyResponse> SkipQuietHoursAsync()
        {
            var end = PolicyEvaluator.NextQuietEnd(policy(), probe.Now.ToLocalTime().DateTime);
            if (end == null)
            {
                throw ApiException.BadRequest("Quiet hours are not set.", "no_quiet_hours");
            }
            quietSkippedUntil = new DateTimeOffset(end.Value, probe.Now.ToLocalTime().Offset);
            return Task.FromResult(PolicySnapshot());
        }

        public Task<PolicyResponse> ResumeQuietHoursAsync()
        {
            quietSkippedUntil = null;
            return Task.FromResult(PolicySnapshot());
        }

        // ---------- plain delegation ----------

        public Task<StatusDto> GetStatusAsync() => inner.GetStatusAsync();

        public Task<StatusDto> ControlAsync(string action)
        {
            if (action == "clear")
            {
                foreach (var a in arbiter.Agents) arbiter.ClearPending(a.Id);
            }
            return inner.ControlAsync(action);
        }

        public Task<StatusDto> JumpAsync(JumpRequest request) => inner.JumpAsync(request);
        public Task<StatusDto> AnsweredAsync(string pauseId, string? sessionId) => inner.AnsweredAsync(pauseId, sessionId);
        public Task<ReplyDto> SubmitReplyAsync(ReplyRequest request) => inner.SubmitReplyAsync(request);
        public Task<RepliesResponse> GetRepliesAsync() => inner.GetRepliesAsync();
        public Task<RepliesResponse> TakeRepliesAsync(TakeRepliesRequest request) => inner.TakeRepliesAsync(request);
        public Task<IReadOnlyList<VoiceDto>> GetVoicesAsync() => inner.GetVoicesAsync();
        public Task<StatusDto> SetVoiceAsync(string voiceId) => inner.SetVoiceAsync(voiceId);
        public Task<StatusDto> SetRateAsync(int rate) => inner.SetRateAsync(rate);
        public Task<StatusDto> SetVolumeAsync(int volume) => inner.SetVolumeAsync(volume);
        public Task<PeekResponse> PeekAsync(string sessionId) => inner.PeekAsync(sessionId);
        public Task<TakeResponse> TakeAsync(string sessionId, TakeRequest request) => inner.TakeAsync(sessionId, request);
        public Task<StatusDto> ReplaceAsync(string sessionId, ReplaceRequest request) => inner.ReplaceAsync(sessionId, request);
        public Task<StatusDto> ReleaseAsync(string sessionId, ReleaseRequest request) => inner.ReleaseAsync(sessionId, request);
        public Task<StatusDto> PatchAsync(string sessionId, PatchRequest request) => inner.PatchAsync(sessionId, request);
    }
}
