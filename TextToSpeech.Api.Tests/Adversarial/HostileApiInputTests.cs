using System.Text.Json;
using TextToSpeech.Api.Tests.Goals;
using Xunit;

// Adversarial input at the HTTP edge (implementation tier), against the whole stack. The promise checked here:
// a hostile or broken request never causes an internal error, never speaks, and always gets a stable error code.
namespace TextToSpeech.Api.Tests.Adversarial
{
    public class HostileApiInputTests
    {
        private readonly FullStackRig rig = new();

        public static IEnumerable<object?[]> BadRequests() => new[]
        {
            // method, path, body
            new object?[] { "POST", "/v1/speak", null },
            new object?[] { "POST", "/v1/speak", "" },
            new object?[] { "POST", "/v1/speak", "not json" },
            new object?[] { "POST", "/v1/speak", "[1,2,3]" },
            new object?[] { "POST", "/v1/speak", "\"just a string\"" },
            new object?[] { "POST", "/v1/speak", "null" },
            new object?[] { "POST", "/v1/speak", "{\"text\":123}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":null}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"   \"}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":{\"nested\":true}}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"hi\",\"mode\":\"explode\"}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"hi\",\"pauses\":[null]}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"hi\",\"pauses\":[{\"at\":-1}]}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"hi\",\"pauses\":\"nope\"}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"hi\",\"voice\":\"x\"}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"hi\",\"agent\":{}}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"hi\",\"agent\":{\"id\":\"a\",\"pid\":-4}}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"hi\",\"agent\":{\"id\":\"a\",\"priority\":1000}}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"hi\",\"expectsReply\":true}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"hi\",\"applyFilters\":true,\"pauses\":[{\"id\":\"p\"}]}" },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"" + new string('{', 5000) + "\"}" + new string('}', 5000) },
            new object?[] { "POST", "/v1/speak", new string('[', 100_000) },
            new object?[] { "POST", "/v1/speak", "{\"text\":\"\\ud800\"}" },
            new object?[] { "GET", "/v1/speak", null },
            new object?[] { "DELETE", "/v1/status", null },
            new object?[] { "post", "/v1/status", null },
            new object?[] { "POST", "/v1/jump", "{\"sentence\":999999,\"word\":0}" },
            new object?[] { "POST", "/v1/jump", "{\"sentence\":-1,\"word\":0}" },
            new object?[] { "POST", "/v1/jump", "{\"sessionId\":\"nope\",\"sentence\":0,\"word\":0}" },
            new object?[] { "PUT", "/v1/rate", "{\"rate\":11}" },
            new object?[] { "PUT", "/v1/rate", "{\"rate\":-2147483648}" },
            new object?[] { "PUT", "/v1/rate", "{}" },
            new object?[] { "PUT", "/v1/volume", "{\"volume\":121}" },
            new object?[] { "PUT", "/v1/volume", "{\"volume\":1e99}" },
            new object?[] { "PUT", "/v1/voice", "{\"id\":\"\"}" },
            new object?[] { "PUT", "/v1/voice", "{\"id\":\"no-such-voice\"}" },
            new object?[] { "POST", "/v1/policy/mute", "{\"minutes\":0}" },
            new object?[] { "POST", "/v1/policy/mute", "{\"minutes\":100000}" },
            new object?[] { "POST", "/v1/agents", "{\"id\":\"" + new string('x', 200) + "\"}" },
            new object?[] { "POST", "/v1/replies", "{\"text\":\"\"}" },
            new object?[] { "POST", "/v1/replies", "{\"text\":\"x\",\"sessionId\":\"s\"}" },
            new object?[] { "POST", "/v1/replies/take", "{\"source\":\"x\",\"waitSeconds\":121}" },
            new object?[] { "POST", "/v1/replies/take", "{\"source\":\"x\",\"waitSeconds\":-1}" },
            new object?[] { "GET", "/v1/sessions/../../etc/passwd", null },
            new object?[] { "GET", "/v1/sessions/nope", null },
            new object?[] { "POST", "/v1/sessions/nope/take", null },
            new object?[] { "POST", "/v1/sessions/nope/replace", "{\"handoffId\":\"h\",\"text\":\"x\"}" },
            new object?[] { "PATCH", "/v1/sessions/nope", "{\"fromOffset\":0,\"text\":\"x\"}" },
            new object?[] { "PATCH", "/v1/sessions/nope", "{\"fromOffset\":-1,\"text\":\"x\"}" },
            new object?[] { "POST", "/v1/pauses/nope/answered", null },
            new object?[] { "POST", "/v1/next", null },
            new object?[] { "POST", "/v1/inbox/nope/play", null },
            new object?[] { "POST", "/v1/prewarm", "{\"text\":\"\"}" },
            new object?[] { "GET", "/", null },
            new object?[] { "GET", "/v2/status", null },
            new object?[] { "GET", "/v1", null },
            new object?[] { "GET", "/v1/status/extra/parts", null },
            new object?[] { "GET", "//v1//status//", null },
        };

        [Theory]
        [MemberData(nameof(BadRequests))]
        public async Task A_bad_request_gets_a_stable_error_and_never_an_internal_error_or_speech(string method, string path, string? body)
        {
            var r = await rig.Send(method, path, body);
            Assert.NotEqual(500, r.Status);
            Assert.Empty(rig.Engine.Calls);
            if (r.Status >= 400)
            {
                var error = JsonDocument.Parse(r.Json!).RootElement.GetProperty("error");
                Assert.Matches("^[a-z_]+$", error.GetProperty("code").GetString()!);
                Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()));
            }
        }

        [Fact]
        public async Task A_body_over_the_limit_is_refused_as_too_large_before_parsing()
        {
            var r = await rig.Send("POST", "/v1/speak", "{\"text\":\"" + new string('a', ApiRouter.MaxBodyChars) + "\"}");
            Assert.Equal(413, r.Status);
            Assert.Equal("too_large", Req.ErrorCode(r));
            Assert.Empty(rig.Engine.Calls);
        }

        [Fact]
        public async Task Text_just_under_the_limit_is_accepted_and_read()
        {
            string text = string.Concat(Enumerable.Repeat("Some words here. ", 50_000));
            Assert.True(text.Length < ApiRouter.MaxBodyChars - 100);
            var r = await rig.Send("POST", "/v1/speak", new { text });
            Assert.Equal(202, r.Status);
            Assert.Single(rig.Engine.Calls);
        }

        [Fact]
        public async Task Unknown_fields_are_ignored_so_newer_clients_still_work()
        {
            var r = await rig.Send("POST", "/v1/speak", "{\"text\":\"Hello.\",\"futureField\":{\"a\":[1,2]},\"another\":true}");
            Assert.Equal(202, r.Status);
            Assert.Equal(new[] { "Hello." }, rig.Spoken);
        }

        [Theory]
        [InlineData("{\"TEXT\":\"Hi.\"}")]
        [InlineData("{\"Text\":\"Hi.\"}")]
        public async Task Field_names_are_matched_without_case(string body)
        {
            Assert.Equal(202, (await rig.Send("POST", "/v1/speak", body)).Status);
        }

        [Fact]
        public async Task Exactly_fifty_pauses_are_allowed_and_fifty_one_are_not()
        {
            string text = string.Join("\n\n", Enumerable.Range(0, 60).Select(i => "Para " + i + "."));
            object Pauses(int n) => new { text, pauses = Enumerable.Range(0, n).Select(i => new { id = "p" + i }).ToArray() };
            var over = await rig.Send("POST", "/v1/speak", Pauses(51));
            Assert.Equal("too_many_pauses", Req.ErrorCode(over));
            Assert.Equal(202, (await rig.Send("POST", "/v1/speak", Pauses(50))).Status);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("Bearer")]
        [InlineData("Bearer ")]
        [InlineData("Basic dGVzdA==")]
        [InlineData("Bearer test-token-and-more")]
        [InlineData("Bearer TEST-TOKEN")]
        [InlineData("Bearer test-toke")]
        public async Task A_wrong_token_is_refused_for_every_route(string? auth)
        {
            foreach (var (method, path) in new[] { ("GET", "/v1/status"), ("POST", "/v1/speak"), ("POST", "/v1/clear"), ("GET", "/v1/inbox"), ("POST", "/v1/replies/take") })
            {
                var headers = new Dictionary<string, string> { ["Host"] = "127.0.0.1:" + Req.Port };
                if (auth != null) headers["Authorization"] = auth;
                var r = await rig.Router.HandleAsync(new ApiRequest(method, path, null, headers, "{\"text\":\"x\",\"source\":\"s\"}"));
                Assert.Equal(401, r.Status);
            }
            Assert.Empty(rig.Engine.Calls);
        }

        [Theory]
        [InlineData("evil.example:47821")]
        [InlineData("127.0.0.1")]
        [InlineData("127.0.0.1:1")]
        [InlineData("127.0.0.2:47821")]
        [InlineData("0.0.0.0:47821")]
        [InlineData("localhost.evil.com:47821")]
        [InlineData("")]
        public async Task A_foreign_host_header_is_refused_even_with_the_right_token(string host)
        {
            var r = await rig.Router.HandleAsync(Req.Make("POST", "/v1/speak", "{\"text\":\"x\"}", host: host));
            Assert.Equal(403, r.Status);
            Assert.Empty(rig.Engine.Calls);
        }

        [Theory]
        [InlineData("https://evil.example")]
        [InlineData("null")]
        [InlineData("http://127.0.0.1:47821")]
        [InlineData("")]
        public async Task Any_browser_origin_is_refused_even_with_the_right_token(string origin)
        {
            var r = await rig.Router.HandleAsync(Req.Make("POST", "/v1/speak", "{\"text\":\"x\"}", origin: origin));
            Assert.Equal(403, r.Status);
            Assert.Equal("forbidden_origin", Req.ErrorCode(r));
            Assert.Empty(rig.Engine.Calls);
        }

        [Fact]
        public async Task Error_messages_never_echo_the_text_that_was_sent()
        {
            const string secret = "MY-PRIVATE-DIARY-ENTRY";
            foreach (var body in new[]
            {
                "{\"text\":\"" + secret + "\",\"mode\":\"bad\"}",
                "{\"text\":\"" + secret + "\",\"voice\":\"x\"}",
                "{\"text\":\"" + secret + "\",\"expectsReply\":true}",
                "{\"text\":\"" + secret + "\"",
            })
            {
                var r = await rig.Send("POST", "/v1/speak", body);
                Assert.True(r.Status >= 400);
                Assert.DoesNotContain(secret, r.Json);
            }
        }

        [Fact]
        public async Task A_flood_of_requests_leaves_the_state_consistent()
        {
            for (int i = 0; i < 300; i++)
            {
                string action = (i % 6) switch { 0 => "pause", 1 => "resume", 2 => "skip", 3 => "back", 4 => "toggle", _ => "stop" };
                await rig.Send("POST", "/v1/speak", new { text = "Request " + i + ". Second part.", mode = i % 3 == 0 ? "interrupt" : "queue" });
                await rig.Send("POST", "/v1/" + action);
                if (i % 7 == 0) rig.FinishAll(3);
                var status = await rig.Send("GET", "/v1/status");
                Assert.Equal(200, status.Status);
                Assert.True(rig.Engine.Calls.Count(c => !c.Done.Task.IsCompleted) <= 1);
            }
        }
    }
}
