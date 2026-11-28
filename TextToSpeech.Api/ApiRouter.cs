using TextToSpeech.Core.Diagnostics;
using System.Text.Json;
using TextToSpeech.Api.Arbitration;

namespace TextToSpeech.Api
{
    /// <summary>
    /// Turns an <see cref="ApiRequest"/> into a call on <see cref="IReadingHost"/> and a JSON response:
    /// security check, routing, input validation and error mapping. No HTTP server in here; the app's
    /// listener builds the request and writes the response. <c>GET /v1/events</c> (a stream) is handled
    /// by the listener, which calls <see cref="Authorize"/> itself.
    /// </summary>
    public sealed class ApiRouter
    {
        public const int ApiVersion = 1;
        public const int MaxBodyChars = 1_000_000;

        private static readonly HashSet<string> ControlActions = new() { "pause", "resume", "toggle", "skip", "back", "stop", "clear", "next" };

        private readonly IReadingHost host;
        private readonly ApiSecurity security;

        public ApiRouter(IReadingHost host, ApiSecurity security)
        {
            this.host = host;
            this.security = security;
        }

        public ApiResponse? Authorize(ApiRequest request) => security.Check(request);

        public async Task<ApiResponse> HandleAsync(ApiRequest request)
        {
            var denied = security.Check(request);
            if (denied != null)
            {
                return denied;
            }
            try
            {
                if (request.Body != null && request.Body.Length > MaxBodyChars)
                {
                    throw new ApiException(413, "too_large", "Request body is too large.");
                }
                return await RouteAsync(request);
            }
            catch (ApiException e)
            {
                return ApiSecurity.Error(e.HttpStatus, e.Code, e.Message);
            }
            catch (JsonException)
            {
                return ApiSecurity.Error(400, "bad_json", "Request body is not valid JSON.");
            }
            catch (Exception ex)
            {
                // Details stay in the app (type and route in the log, never the message, query or body: they can hold read text).
                AppLog.Warn($"API handler failed ({request.Method} {request.Path}): {ex.GetType().Name}");
                // Do not leak internals over the wire.
                return ApiSecurity.Error(500, "internal", "Internal error.");
            }
        }

        private async Task<ApiResponse> RouteAsync(ApiRequest request)
        {
            string method = request.Method.ToUpperInvariant();
            string[] parts = request.Path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0] != "v1")
            {
                throw ApiException.NotFound("Unknown route.");
            }

            switch (parts[1])
            {
                case "status" when parts.Length == 2:
                    Expect(method, "GET");
                    return Ok(await host.GetStatusAsync());

                case "voices" when parts.Length == 2:
                    Expect(method, "GET");
                    return Ok(await host.GetVoicesAsync());

                case "speak" when parts.Length == 2:
                    Expect(method, "POST");
                    return Accepted(await host.SpeakAsync(ValidateSpeak(Body<SpeakRequest>(request))));

                case "prewarm" when parts.Length == 2:
                    if (method == "GET")
                    {
                        return Ok(await host.GetPrewarmAsync());
                    }
                    Expect(method, "POST");
                    return Ok(await host.PrewarmAsync(ValidatePrewarm(Body<PrewarmRequest>(request))));

                case "prewarm" when parts.Length == 3 && parts[2] == "cancel":
                    Expect(method, "POST");
                    return Ok(await host.CancelPrewarmAsync(BodyOrDefault(request, new CancelPrewarmRequest())));

                case "jump" when parts.Length == 2:
                    Expect(method, "POST");
                    return Ok(await host.JumpAsync(ValidateJump(Body<JumpRequest>(request))));

                case "voice" when parts.Length == 2:
                    Expect(method, "PUT");
                    return Ok(await host.SetVoiceAsync(Required(Body<VoiceRequest>(request).Id, "id")));

                case "rate" when parts.Length == 2:
                    Expect(method, "PUT");
                    return Ok(await host.SetRateAsync(InRange(Body<RateRequest>(request).Rate, "rate", -10, 10)));

                case "volume" when parts.Length == 2:
                    Expect(method, "PUT");
                    return Ok(await host.SetVolumeAsync(InRange(Body<VolumeRequest>(request).Volume, "volume", 0, 120)));

                case "agents":
                case "policy":
                    return await RouteArbitrationAsync(method, parts, request);

                case "inbox":
                case "quiet":
                    return await RouteInboxAsync(method, parts);

                case "pauses" when parts.Length == 4 && parts[3] == "answered":
                    Expect(method, "POST");
                    return Ok(await host.AnsweredAsync(parts[2], BodyOrDefault(request, new AnsweredRequest(null)).SessionId));

                case "replies" when parts.Length == 2:
                    if (method == "GET")
                    {
                        return Ok(await host.GetRepliesAsync());
                    }
                    Expect(method, "POST");
                    return Accepted(await host.SubmitReplyAsync(ValidateReply(Body<ReplyRequest>(request))));

                case "replies" when parts.Length == 3 && parts[2] == "take":
                    Expect(method, "POST");
                    return Ok(await host.TakeRepliesAsync(ValidateTakeReplies(Body<TakeRepliesRequest>(request))));

                case "sessions" when parts.Length == 3:
                    if (method == "GET")
                    {
                        return Ok(await host.PeekAsync(parts[2]));
                    }
                    Expect(method, "PATCH");
                    return Ok(await host.PatchAsync(parts[2], ValidatePatch(Body<PatchRequest>(request))));

                case "sessions" when parts.Length == 4:
                    Expect(method, "POST");
                    switch (parts[3])
                    {
                        case "take":
                            return Ok(await host.TakeAsync(parts[2], ValidateTake(BodyOrDefault(request, new TakeRequest(null, null, null)))));
                        case "replace":
                            return Ok(await host.ReplaceAsync(parts[2], ValidateReplace(Body<ReplaceRequest>(request))));
                        case "release":
                            return Ok(await host.ReleaseAsync(parts[2], BodyOrDefault(request, new ReleaseRequest(null))));
                    }
                    break;

                default:
                    if (parts.Length == 2 && ControlActions.Contains(parts[1]))
                    {
                        Expect(method, "POST");
                        return Ok(await host.ControlAsync(parts[1]));
                    }
                    break;
            }
            throw ApiException.NotFound("Unknown route.");
        }

        /// <summary>Reads kept during quiet hours (GET, DELETE one, clear, play) and "skip quiet hours for now".</summary>
        private async Task<ApiResponse> RouteInboxAsync(string method, string[] parts)
        {
            if (host is not IInboxHost inbox)
            {
                throw ApiException.NotFound("The inbox is not available.");
            }
            if (parts[1] == "quiet")
            {
                if (parts.Length == 3 && parts[2] == "skip")
                {
                    Expect(method, "POST");
                    return Ok(await inbox.SkipQuietHoursAsync());
                }
                if (parts.Length == 3 && parts[2] == "resume")
                {
                    Expect(method, "POST");
                    return Ok(await inbox.ResumeQuietHoursAsync());
                }
                throw ApiException.NotFound("Unknown route.");
            }
            if (parts.Length == 2)
            {
                Expect(method, "GET");
                return Ok(await inbox.GetInboxAsync());
            }
            if (parts.Length == 3 && parts[2] == "clear")
            {
                Expect(method, "POST");
                return Ok(await inbox.ClearInboxAsync());
            }
            if (parts.Length == 3 && parts[2] == "play")
            {
                Expect(method, "POST");
                return Ok(await inbox.PlayInboxAsync(null));
            }
            if (parts.Length == 3)
            {
                Expect(method, "DELETE");
                return Ok(await inbox.RemoveInboxAsync(parts[2]));
            }
            if (parts.Length == 4 && parts[3] == "play")
            {
                Expect(method, "POST");
                return Ok(await inbox.PlayInboxAsync(parts[2]));
            }
            throw ApiException.NotFound("Unknown route.");
        }

        private async Task<ApiResponse> RouteArbitrationAsync(string method, string[] parts, ApiRequest request)
        {
            if (host is not IArbiterHost arb)
            {
                throw ApiException.NotFound("Arbitration is not available.");
            }
            if (parts[1] == "policy")
            {
                if (parts.Length == 2)
                {
                    Expect(method, "GET");
                    return Ok(await arb.GetPolicyAsync());
                }
                if (parts.Length == 3 && parts[2] == "mute")
                {
                    Expect(method, "POST");
                    return Ok(await arb.MuteAsync(InRange(Body<MuteRequest>(request).Minutes, "minutes", 1, 720)));
                }
                throw ApiException.NotFound("Unknown route.");
            }
            if (parts.Length == 2)
            {
                if (method == "GET")
                {
                    return Ok(await arb.GetArbiterAsync());
                }
                Expect(method, "POST");
                return Ok(await arb.RegisterAsync(ValidateAgent(Body<AgentRef>(request))));
            }
            if (parts.Length == 3 && parts[2] == "prompt")
            {
                Expect(method, "POST");
                return Ok(await arb.PromptAsync(ValidateAgent(Body<AgentRef>(request))));
            }
            if (parts.Length == 3 && parts[2] == "focus")
            {
                Expect(method, "POST");
                return Ok(await arb.FocusAsync(ValidateAgent(Body<AgentRef>(request))));
            }
            if (parts.Length == 3)
            {
                Expect(method, "DELETE");
                return Ok(await arb.UnregisterAsync(parts[2]));
            }
            throw ApiException.NotFound("Unknown route.");
        }

        // ---- Validation ----

        public static AgentRef ValidateAgent(AgentRef a)
        {
            Required(a.Id, "agent.id");
            if (a.Id!.Length > 128 || (a.Label?.Length ?? 0) > 80 || (a.TitleHint?.Length ?? 0) > 200)
            {
                throw ApiException.BadRequest("agent id, label or titleHint is too long.");
            }
            if (a.Pid.HasValue && a.Pid.Value <= 0)
            {
                throw ApiException.BadRequest("agent.pid must be positive.");
            }
            if (a.Priority.HasValue && (a.Priority.Value < -100 || a.Priority.Value > 100))
            {
                throw ApiException.BadRequest("agent.priority must be between -100 and 100.");
            }
            return a;
        }

        private static PrewarmRequest ValidatePrewarm(PrewarmRequest r)
        {
            if (string.IsNullOrWhiteSpace(r.Text))
            {
                throw ApiException.BadRequest("text is required.");
            }
            if ((r.Agent?.Id?.Length ?? 0) > 200)
            {
                throw ApiException.BadRequest("agent.id is too long.");
            }
            return r;
        }

        private static SpeakRequest ValidateSpeak(SpeakRequest r)
        {
            if (string.IsNullOrWhiteSpace(r.Text))
            {
                throw ApiException.BadRequest("text is required.");
            }
            if (!SpeakModes.TryParse(r.Mode, out var speakMode))
            {
                throw ApiException.BadRequest("mode must be queue, interrupt or if-idle.");
            }
            if (r.Pauses != null)
            {
                if (r.Pauses.Count > 50)
                {
                    throw ApiException.BadRequest("At most 50 pauses per request.", "too_many_pauses");
                }
                foreach (var p in r.Pauses)
                {
                    if (p == null || (p.At.HasValue && p.At.Value < 0) || (p.Id?.Length ?? 0) > 64 || (p.Label?.Length ?? 0) > 1000)
                    {
                        throw ApiException.BadRequest("A pause needs an id of at most 64 characters, a label of at most 1000, and an at of 0 or more.", "bad_pause");
                    }
                }
            }
            if (r.ExpectsReply == true && (r.Pauses?.Count ?? 0) == 0)
            {
                throw ApiException.BadRequest("expectsReply needs pauses: the reply answers one of them.", "reply_needs_pause");
            }
            if (r.Voice != null || r.Rate.HasValue || r.Volume.HasValue)
            {
                throw ApiException.BadRequest("Per-request voice, rate and volume are not supported yet. Use PUT /v1/voice, /v1/rate and /v1/volume.", "unsupported_override");
            }
            return r with { Mode = SpeakModes.ToWire(speakMode), Agent = r.Agent == null ? null : ValidateAgent(r.Agent) };
        }

        public const int MaxReplyChars = 10_000;
        public const int MaxWaitSeconds = 120;

        private static ReplyRequest ValidateReply(ReplyRequest r)
        {
            if (string.IsNullOrWhiteSpace(r.Text) || r.Text.Length > MaxReplyChars)
            {
                throw ApiException.BadRequest($"text is required (at most {MaxReplyChars} characters).");
            }
            if ((r.SessionId != null || r.PauseId != null) && string.IsNullOrWhiteSpace(r.PauseId))
            {
                throw ApiException.BadRequest("pauseId is required when sessionId is given.");
            }
            return r;
        }

        private static TakeRepliesRequest ValidateTakeReplies(TakeRepliesRequest r)
        {
            if (string.IsNullOrWhiteSpace(r.Source) && string.IsNullOrWhiteSpace(r.SessionId))
            {
                throw ApiException.BadRequest("source or sessionId is required: taking replies removes them, so say whose.", "reply_filter_required");
            }
            if (r.WaitSeconds.HasValue && (r.WaitSeconds.Value < 0 || r.WaitSeconds.Value > MaxWaitSeconds))
            {
                throw ApiException.BadRequest($"waitSeconds must be between 0 and {MaxWaitSeconds}.");
            }
            return r;
        }

        private static JumpRequest ValidateJump(JumpRequest r)
        {
            if (r.Sentence < 0 || r.Word < 0)
            {
                throw ApiException.BadRequest("sentence and word must be 0 or more.");
            }
            return r;
        }

        private static TakeRequest ValidateTake(TakeRequest r)
        {
            string from = r.From ?? "word";
            if (from != "word" && from != "sentence")
            {
                throw ApiException.BadRequest("from must be word or sentence.");
            }
            if (r.LeaseSeconds.HasValue && r.LeaseSeconds.Value < 1)
            {
                throw ApiException.BadRequest("leaseSeconds must be 1 or more.");
            }
            return r with { From = from };
        }

        private static ReplaceRequest ValidateReplace(ReplaceRequest r)
        {
            Required(r.HandoffId, "handoffId");
            if (r.Text == null)
            {
                throw ApiException.BadRequest("text is required (use an empty string to drop the remainder).");
            }
            string placement = r.Placement ?? "front";
            if (placement != "front" && placement != "end")
            {
                throw ApiException.BadRequest("placement must be front or end.");
            }
            int startAt = r.StartAt ?? 0;
            if (startAt < 0 || startAt > r.Text.Length)
            {
                throw ApiException.BadRequest("startAt is outside the new text.", "bad_start_at");
            }
            return r with { Placement = placement, StartAt = startAt, AutoResume = r.AutoResume ?? true };
        }

        private static PatchRequest ValidatePatch(PatchRequest r)
        {
            if (!r.FromOffset.HasValue || r.FromOffset.Value < 0)
            {
                throw ApiException.BadRequest("fromOffset is required and must be 0 or more.");
            }
            if (r.Text == null)
            {
                throw ApiException.BadRequest("text is required.");
            }
            return r;
        }

        private static string Required(string? value, string name) =>
            string.IsNullOrWhiteSpace(value) ? throw ApiException.BadRequest($"{name} is required.") : value;

        private static int InRange(int? value, string name, int min, int max)
        {
            if (!value.HasValue || value.Value < min || value.Value > max)
            {
                throw ApiException.BadRequest($"{name} must be between {min} and {max}.");
            }
            return value.Value;
        }

        // ---- Plumbing ----

        private static void Expect(string actual, string expected)
        {
            if (actual != expected)
            {
                throw new ApiException(405, "method_not_allowed", $"Use {expected} for this route.");
            }
        }

        private static T Body<T>(ApiRequest request) where T : class
        {
            if (string.IsNullOrWhiteSpace(request.Body))
            {
                throw ApiException.BadRequest("A JSON body is required.");
            }
            return JsonSerializer.Deserialize<T>(request.Body, ApiJson.Options)
                ?? throw ApiException.BadRequest("A JSON object body is required.");
        }

        private static T BodyOrDefault<T>(ApiRequest request, T fallback) where T : class =>
            string.IsNullOrWhiteSpace(request.Body) ? fallback : Body<T>(request);

        private static ApiResponse Ok(object body) => new(200, JsonSerializer.Serialize(body, ApiJson.Options));

        private static ApiResponse Accepted(object body) => new(202, JsonSerializer.Serialize(body, ApiJson.Options));
    }
}
