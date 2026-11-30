using System.Text.Json;
using TextToSpeech.Api;
using Xunit;

namespace TextToSpeech.Api.Tests
{
    public class ApiRouterTests
    {
        private readonly FakeHost host = new();
        private readonly ApiRouter router;

        public ApiRouterTests() => router = new ApiRouter(host, new ApiSecurity(Req.Token, Req.Port));

        private Task<ApiResponse> Send(string method, string path, string? body = null) =>
            router.HandleAsync(Req.Make(method, path, body));

        [Fact]
        public async Task Status_returns_camel_case_json()
        {
            var r = await Send("GET", "/v1/status");
            Assert.Equal(200, r.Status);
            var root = JsonDocument.Parse(r.Json!).RootElement;
            Assert.Equal("idle", root.GetProperty("state").GetString());
            Assert.Equal(1, root.GetProperty("apiVersion").GetInt32());
            Assert.Equal("hidden", root.GetProperty("window").GetProperty("mode").GetString());
        }

        [Fact]
        public async Task Speak_applies_defaults_and_returns_202()
        {
            var r = await Send("POST", "/v1/speak", "{\"text\":\"Build finished.\",\"source\":\"claude-code\"}");
            Assert.Equal(202, r.Status);
            Assert.Equal("queue", host.LastSpeak!.Mode);
            Assert.Equal("claude-code", host.LastSpeak.Source);
            Assert.Equal("s_1", JsonDocument.Parse(r.Json!).RootElement.GetProperty("sessionId").GetString());
        }

        // Request validation in the router: every bad request is a 400 with its error code and never reaches the host.
        [Theory]
        [InlineData("POST", "/v1/speak", null, "bad_request")]                                              // no body
        [InlineData("POST", "/v1/speak", "{nope", "bad_json")]
        [InlineData("POST", "/v1/speak", "{}", "bad_request")]
        [InlineData("POST", "/v1/speak", "{\"text\":\"  \"}", "bad_request")]
        [InlineData("POST", "/v1/speak", "{\"text\":\"hi\",\"mode\":\"shout\"}", "bad_request")]
        [InlineData("POST", "/v1/speak", "{\"text\":\"hi\",\"rate\":3}", "unsupported_override")]           // per-request overrides are not supported yet
        [InlineData("POST", "/v1/speak", "{\"text\":\"hi\",\"volume\":50}", "unsupported_override")]
        [InlineData("POST", "/v1/speak", "{\"text\":\"hi\",\"voice\":\"x\"}", "unsupported_override")]
        [InlineData("POST", "/v1/speak", "{\"text\":\"Hello.\",\"expectsReply\":true}", "reply_needs_pause")]
        [InlineData("POST", "/v1/sessions/s_1/replace", "{\"text\":\"x\"}", "bad_request")]                                       // no handoff id
        [InlineData("POST", "/v1/sessions/s_1/replace", "{\"handoffId\":\"h\"}", "bad_request")]                                   // no text
        [InlineData("POST", "/v1/sessions/s_1/replace", "{\"handoffId\":\"h\",\"text\":\"x\",\"placement\":\"middle\"}", "bad_request")]
        [InlineData("POST", "/v1/sessions/s_1/replace", "{\"handoffId\":\"h\",\"text\":\"x\",\"startAt\":5}", "bad_start_at")]      // beyond text
        [InlineData("POST", "/v1/sessions/s_1/take", "{\"from\":\"paragraph\"}", "bad_request")]
        [InlineData("POST", "/v1/sessions/s_1/take", "{\"leaseSeconds\":0}", "bad_request")]
        [InlineData("PATCH", "/v1/sessions/s_1", "{\"text\":\"x\"}", "bad_request")]                                             // no fromOffset
        [InlineData("POST", "/v1/replies", "{}", "bad_request")]
        [InlineData("POST", "/v1/replies", "{\"text\":\"  \"}", "bad_request")]
        [InlineData("POST", "/v1/replies", "{\"text\":\"hi\",\"sessionId\":\"s_1\"}", "bad_request")]                             // a session without a pause id
        [InlineData("POST", "/v1/replies/take", "{\"source\":\"claude-code\",\"waitSeconds\":9999}", "bad_request")]
        [InlineData("POST", "/v1/replies/take", "{}", "reply_filter_required")]                                                  // taking replies without saying whose
        [InlineData("POST", "/v1/replies/take", "{\"waitSeconds\":5}", "reply_filter_required")]
        public async Task Bad_requests_are_400_with_their_code_and_not_forwarded(string method, string path, string? body, string code)
        {
            var r = await Send(method, path, body);
            Assert.Equal(400, r.Status);
            Assert.Equal(code, Req.ErrorCode(r));
            Assert.Empty(host.Calls);
        }

        [Theory]
        [InlineData("pause")]
        [InlineData("resume")]
        [InlineData("toggle")]
        [InlineData("skip")]
        [InlineData("back")]
        [InlineData("stop")]
        [InlineData("clear")]
        public async Task Control_routes_call_the_host(string action)
        {
            var r = await Send("POST", "/v1/" + action);
            Assert.Equal(200, r.Status);
            Assert.Equal(new[] { action }, host.Calls);
        }

        [Fact]
        public async Task Wrong_method_is_405_and_unknown_route_is_404()
        {
            Assert.Equal(405, (await Send("GET", "/v1/pause")).Status);
            Assert.Equal(405, (await Send("POST", "/v1/status")).Status);
            Assert.Equal(404, (await Send("GET", "/v1/nothing")).Status);
            Assert.Equal(404, (await Send("GET", "/v2/status")).Status);
            Assert.Equal(404, (await Send("GET", "/")).Status);
        }

        [Fact]
        public async Task Voice_rate_and_volume_are_validated_and_forwarded()
        {
            Assert.Equal(200, (await Send("PUT", "/v1/voice", "{\"id\":\"piper-amy\"}")).Status);
            Assert.Equal(200, (await Send("PUT", "/v1/rate", "{\"rate\":-3}")).Status);
            Assert.Equal(200, (await Send("PUT", "/v1/volume", "{\"volume\":0}")).Status);
            Assert.Equal(200, (await Send("PUT", "/v1/volume", "{\"volume\":120}")).Status);
            Assert.Equal(new[] { "voice:piper-amy", "rate:-3", "volume:0", "volume:120" }, host.Calls);

            Assert.Equal(400, (await Send("PUT", "/v1/rate", "{\"rate\":99}")).Status);
            Assert.Equal(400, (await Send("PUT", "/v1/volume", "{}")).Status);
            Assert.Equal(400, (await Send("PUT", "/v1/volume", "{\"volume\":121}")).Status);
            Assert.Equal(400, (await Send("PUT", "/v1/voice", "{}")).Status);
        }

        [Fact]
        public async Task Voices_lists_from_the_host()
        {
            var r = await Send("GET", "/v1/voices");
            Assert.Equal("v1", JsonDocument.Parse(r.Json!).RootElement[0].GetProperty("id").GetString());
        }

        [Fact]
        public async Task Peek_take_replace_release_patch_route_with_the_session_id()
        {
            Assert.Equal(200, (await Send("GET", "/v1/sessions/current")).Status);
            Assert.Equal(200, (await Send("POST", "/v1/sessions/s_1/take")).Status); // body optional
            Assert.Equal(200, (await Send("POST", "/v1/sessions/s_1/release")).Status);
            Assert.Equal(200, (await Send("PATCH", "/v1/sessions/s_1", "{\"ifRevision\":1,\"fromOffset\":5,\"text\":\"x\"}")).Status);
            Assert.Equal(new[] { "peek:current", "take:s_1", "release:s_1", "patch:s_1" }, host.Calls);
            Assert.Equal("word", host.LastTake!.From);
        }

        [Fact]
        public async Task Replace_defaults_placement_front_and_autoresume()
        {
            var r = await Send("POST", "/v1/sessions/s_1/replace", "{\"handoffId\":\"h_1\",\"text\":\"New rest.\"}");
            Assert.Equal(200, r.Status);
            Assert.Equal("front", host.LastReplace!.Placement);
            Assert.Equal(0, host.LastReplace.StartAt);
            Assert.True(host.LastReplace.AutoResume);
        }

        [Fact]
        public async Task Host_api_errors_become_error_json_with_their_status()
        {
            var failing = new ApiRouter(new ThrowingHost(), new ApiSecurity(Req.Token, Req.Port));
            var r = await failing.HandleAsync(Req.Make("POST", "/v1/sessions/s_1/replace", "{\"handoffId\":\"h\",\"text\":\"x\"}"));
            Assert.Equal(409, r.Status);
            Assert.Equal("handoff_closed", Req.ErrorCode(r));
        }

        [Fact]
        public async Task Unexpected_exceptions_are_500_without_details()
        {
            var failing = new ApiRouter(new CrashingHost(), new ApiSecurity(Req.Token, Req.Port));
            var r = await failing.HandleAsync(Req.Make("GET", "/v1/status"));
            Assert.Equal(500, r.Status);
            Assert.DoesNotContain("secret", r.Json);
        }

        private sealed class ThrowingHost : IReadingHost
        {
            private static Exception Fail() => ApiException.Conflict("handoff_closed", "closed");
            public Task<StatusDto> GetStatusAsync() => throw Fail();
            public Task<SpeakResponse> SpeakAsync(SpeakRequest r) => throw Fail();
            public Task<StatusDto> ControlAsync(string a) => throw Fail();
            public Task<StatusDto> JumpAsync(JumpRequest r) => throw Fail();
            public Task<IReadOnlyList<VoiceDto>> GetVoicesAsync() => throw Fail();
            public Task<StatusDto> SetVoiceAsync(string v) => throw Fail();
            public Task<StatusDto> SetRateAsync(int v) => throw Fail();
            public Task<StatusDto> SetVolumeAsync(int v) => throw Fail();
            public Task<PeekResponse> PeekAsync(string s) => throw Fail();
            public Task<TakeResponse> TakeAsync(string s, TakeRequest r) => throw Fail();
            public Task<StatusDto> ReplaceAsync(string s, ReplaceRequest r) => throw Fail();
            public Task<StatusDto> ReleaseAsync(string s, ReleaseRequest r) => throw Fail();
            public Task<StatusDto> PatchAsync(string s, PatchRequest r) => throw Fail();
        }

        private sealed class CrashingHost : IReadingHost
        {
            private static Exception Fail() => new InvalidOperationException("secret path C:\\Users\\x");
            public Task<StatusDto> GetStatusAsync() => throw Fail();
            public Task<SpeakResponse> SpeakAsync(SpeakRequest r) => throw Fail();
            public Task<StatusDto> ControlAsync(string a) => throw Fail();
            public Task<StatusDto> JumpAsync(JumpRequest r) => throw Fail();
            public Task<IReadOnlyList<VoiceDto>> GetVoicesAsync() => throw Fail();
            public Task<StatusDto> SetVoiceAsync(string v) => throw Fail();
            public Task<StatusDto> SetRateAsync(int v) => throw Fail();
            public Task<StatusDto> SetVolumeAsync(int v) => throw Fail();
            public Task<PeekResponse> PeekAsync(string s) => throw Fail();
            public Task<TakeResponse> TakeAsync(string s, TakeRequest r) => throw Fail();
            public Task<StatusDto> ReplaceAsync(string s, ReplaceRequest r) => throw Fail();
            public Task<StatusDto> ReleaseAsync(string s, ReleaseRequest r) => throw Fail();
            public Task<StatusDto> PatchAsync(string s, PatchRequest r) => throw Fail();
        }
    }
}
