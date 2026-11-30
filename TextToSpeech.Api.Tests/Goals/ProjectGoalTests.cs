using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TextToSpeech.Api;
using TextToSpeech.Api.Arbitration;
using TextToSpeech.Core.Diagnostics;
using TextToSpeech.Core.Reading;
using Xunit;

// GOAL tests for the project's purpose and lasting promises (docs/goals/project.md, ids PRJ-n; the principles are in
// docs/design/project-principles.md). They go through the stable edges callers use (real loopback HTTP and the router),
// not the internals, so they survive a redesign. Do not change or weaken one without discussing the goal first
// (docs/goals/README.md).
namespace TextToSpeech.Api.Tests.Goals
{
    /// <summary>Goals checked over real loopback HTTP, against the real listener, router and host (fake engine and app shell).</summary>
    public class ProjectHttpGoalTests : IDisposable
    {
        private const string Token = "goal-test-token";
        private readonly HostRig rig = new();
        private readonly LocalApiServer server;
        private readonly HttpClient http = new();

        public ProjectHttpGoalTests()
        {
            server = new LocalApiServer(rig.Host, Token, work => work());
            server.Start(FreePort());
            http.BaseAddress = new Uri($"http://127.0.0.1:{server.Port}");
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            http.Timeout = TimeSpan.FromSeconds(10);
        }

        public void Dispose()
        {
            server.Dispose();
            http.Dispose();
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

        private Task<HttpResponseMessage> Speak(string text) =>
            http.PostAsync("/v1/speak", Json(JsonSerializer.Serialize(new { text })));

        private async Task WarmUp() => Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/v1/status")).StatusCode);

        // ---- PRJ-1: Stop within 250 ms ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-1")]
        public async Task Stop_over_the_api_takes_effect_within_250_ms_while_the_engine_is_busy()
        {
            await WarmUp();
            await Speak("A long sentence the engine is still busy making. Another one after it.");
            Assert.Single(rig.Engine.Calls);   // the engine is busy and never finishes by itself

            var clock = Stopwatch.StartNew();
            var res = await http.PostAsync("/v1/stop", null);
            clock.Stop();

            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.True(clock.ElapsedMilliseconds < 250, $"Stop took {clock.ElapsedMilliseconds} ms");
            Assert.True(rig.Engine.Calls[0].Cancelled, "the engine was not told to stop");
            Assert.False(rig.Reading.IsPlaying);
        }

        // ---- PRJ-3: never frozen (target: never blocked over 500 ms) ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-3")]
        public async Task The_app_answers_quickly_while_a_read_is_stuck_in_the_engine()
        {
            await WarmUp();
            await Speak("This sentence never finishes. Nor does this one.");
            for (int i = 0; i < 20; i++)
            {
                var clock = Stopwatch.StartNew();
                var res = await http.GetAsync(i % 2 == 0 ? "/v1/status" : "/v1/sessions/current");
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
                Assert.True(clock.ElapsedMilliseconds < 500, $"request {i} took {clock.ElapsedMilliseconds} ms");
            }
            var more = Stopwatch.StartNew();
            Assert.Equal(HttpStatusCode.Accepted, (await Speak("Queued behind the stuck one.")).StatusCode);
            Assert.True(more.ElapsedMilliseconds < 500, $"a second speak took {more.ElapsedMilliseconds} ms");
        }

        // ---- PRJ-15: the door is closed by default ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-15")]
        public async Task Without_the_token_from_a_web_page_or_under_another_host_name_nothing_is_read()
        {
            using var anon = new HttpClient { BaseAddress = http.BaseAddress };
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync("/v1/speak", Json("{\"text\":\"no token\"}"))).StatusCode);

            var fromPage = new HttpRequestMessage(HttpMethod.Post, "/v1/speak") { Content = Json("{\"text\":\"from a web page\"}") };
            fromPage.Headers.Add("Origin", "https://example.com");
            Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(fromPage)).StatusCode);

            var rebound = new HttpRequestMessage(HttpMethod.Post, "/v1/speak") { Content = Json("{\"text\":\"dns rebinding\"}") };
            rebound.Headers.Host = "attacker.example";
            Assert.False((await http.SendAsync(rebound)).IsSuccessStatusCode);

            Assert.Empty(rig.Engine.Calls);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-15")]
        public async Task The_api_cannot_be_reached_from_another_machine()
        {
            var lan = Dns.GetHostAddresses(Dns.GetHostName())
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
            if (lan == null)
            {
                return;   // no network address on this machine: nothing to reach it through
            }
            using var remote = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            remote.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            try
            {
                var res = await remote.PostAsync($"http://{lan}:{server.Port}/v1/speak", Json("{\"text\":\"from the network\"}"));
                Assert.False(res.IsSuccessStatusCode, $"answered {res.StatusCode} on {lan}");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // refused or unreachable: what we want
            }
            Assert.Empty(rig.Engine.Calls);
        }

        // ---- PRJ-16: bounded input; the app keeps working ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-16")]
        public async Task Oversized_and_malformed_requests_get_a_plain_error_and_the_app_keeps_working()
        {
            var huge = await Speak(new string('a', ApiRouter.MaxBodyChars + 10));
            Assert.Equal(413, (int)huge.StatusCode);
            Assert.Equal("too_large", ErrorCode(await huge.Content.ReadAsStringAsync()));

            var broken = await http.PostAsync("/v1/speak", Json("{\"text\": \"unterminated"));
            Assert.Equal(400, (int)broken.StatusCode);

            var manyPauses = "{\"text\":\"hi\",\"pauses\":[" + string.Join(",", Enumerable.Repeat("{}", 500)) + "]}";
            Assert.Equal(400, (int)(await http.PostAsync("/v1/speak", Json(manyPauses))).StatusCode);

            Assert.Empty(rig.Engine.Calls);
            Assert.Equal(HttpStatusCode.Accepted, (await Speak("Still working.")).StatusCode);
            Assert.Single(rig.Engine.Calls);
        }

        // ---- PRJ-17: callers never chunk ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-17")]
        public async Task A_whole_message_sent_as_one_text_is_read_completely_and_in_order()
        {
            var sentences = Enumerable.Range(1, 30).Select(i => $"This is sentence number {NumberWords.Spoken(i)}.").ToArray();
            string message = string.Join(" ", sentences.Take(15)) + "\n\n" + string.Join(" ", sentences.Skip(15));
            Assert.Equal(HttpStatusCode.Accepted, (await Speak(message)).StatusCode);

            var spoken = new StringBuilder();
            for (int i = 0; i < 200; i++)
            {
                // The next sentence may start on another thread: give it a moment, then stop when nothing more comes.
                for (int wait = 0; wait < 100 && rig.Engine.Calls.Count <= i; wait++) await Task.Delay(10);
                if (rig.Engine.Calls.Count <= i) break;
                Assert.True(rig.Engine.Calls[i].Text.Length < message.Length / 4, "the app sent one huge chunk to the engine");
                spoken.Append(rig.Engine.Calls[i].Text).Append(' ');
                rig.Engine.Finish(i);
            }
            string all = Regex.Replace(spoken.ToString(), @"\s+", " ");
            int at = 0;
            foreach (var s in sentences)
            {
                int found = all.IndexOf(s, at, StringComparison.Ordinal);
                Assert.True(found >= 0, $"not read in order: {s}");
                at = found + s.Length;
            }
        }

        internal static string ErrorCode(string json) =>
            JsonDocument.Parse(json).RootElement.GetProperty("error").GetProperty("code").GetString()!;
    }

    /// <summary>Goals checked through the router, the same edge the HTTP listener calls.</summary>
    public class ProjectApiGoalTests
    {
        private readonly FakeHost inner = new();
        private readonly FakeProbe probe = new();
        private ReadPolicy policy = new();
        private readonly ApiRouter router;

        public ProjectApiGoalTests()
        {
            router = new ApiRouter(new ArbitratedHost(inner, probe, () => policy, () => false), new ApiSecurity(Req.Token, Req.Port));
        }

        private Task<ApiResponse> Send(string method, string path, string? body = null) => router.HandleAsync(Req.Make(method, path, body));

        private static string AsAgent(string text) =>
            JsonSerializer.Serialize(new { text, agent = new { id = "a1", label = "Claude A" } });

        private void QuietNow()
        {
            var local = probe.Clock.ToLocalTime().DateTime;
            policy = policy with { QuietFrom = local.AddHours(-1).ToString("HH:mm"), QuietTo = local.AddHours(1).ToString("HH:mm") };
        }

        // ---- PRJ-11: a caller that is held back is told why ----

        public static TheoryData<string> Restrictions => new() { "off", "muted", "headphones", "quiet" };

        [Theory, Trait("Tier", "Goal"), Trait("Goal", "PRJ-11")]
        [MemberData(nameof(Restrictions))]
        public async Task A_read_that_is_held_back_says_why_in_a_sentence(string restriction)
        {
            switch (restriction)
            {
                case "off": policy = policy with { Enabled = false }; break;
                case "muted": Assert.Equal(200, (await Send("POST", "/v1/policy/mute", "{\"minutes\":30}")).Status); break;
                case "headphones": policy = policy with { RequireHeadphones = true }; probe.Headphones = false; break;
                case "quiet": QuietNow(); break;
            }

            var r = await Send("POST", "/v1/speak", AsAgent("held back"));
            Assert.True(r.Status < 500, r.Json);
            var root = JsonDocument.Parse(r.Json!).RootElement;
            string reason = root.TryGetProperty("reason", out var rs) && rs.ValueKind == JsonValueKind.String
                ? rs.GetString()!
                : root.TryGetProperty("error", out var e) ? e.GetProperty("message").GetString()! : "";
            Assert.Matches(@"^[A-Z].*\S\.$|^[A-Z].*\)\.?$", reason);   // a sentence a person can read
            Assert.DoesNotContain("speak", inner.Calls);

            // And the policy says the same thing when asked.
            var p = JsonDocument.Parse((await Send("GET", "/v1/policy")).Json!).RootElement;
            Assert.False(p.GetProperty("mayRead").GetBoolean());
            Assert.NotEmpty(p.GetProperty("reasons").EnumerateArray());
        }

        // ---- PRJ-12: the user's controls always work ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-12")]
        public async Task Stop_pause_skip_rate_and_volume_work_while_agents_are_switched_off_muted_and_in_quiet_hours()
        {
            policy = policy with { Enabled = false };
            QuietNow();
            await Send("POST", "/v1/policy/mute", "{\"minutes\":30}");

            foreach (var action in new[] { "stop", "pause", "resume", "skip", "back", "clear" })
            {
                var r = await Send("POST", "/v1/" + action);
                Assert.True(r.Status == 200, $"{action}: {r.Status} {r.Json}");
                Assert.Contains(action, inner.Calls);
            }
            Assert.Equal(200, (await Send("PUT", "/v1/rate", "{\"rate\":2}")).Status);
            Assert.Equal(200, (await Send("PUT", "/v1/volume", "{\"volume\":40}")).Status);
            Assert.Contains("rate:2", inner.Calls);
            Assert.Contains("volume:40", inner.Calls);
        }

        // ---- PRJ-18: every error has a stable code and a sentence ----

        public static TheoryData<string, string, string?, string?> BadRequests => new()
        {
            { "GET", "/v1/nothing-here", null, null },
            { "GET", "/v2/status", null, null },
            { "DELETE", "/v1/status", null, null },
            { "POST", "/v1/speak", "{ not json", null },
            { "POST", "/v1/speak", "{\"text\":\"\"}", null },
            { "POST", "/v1/speak", "{\"text\":\"hi\",\"mode\":\"shout\"}", null },
            { "POST", "/v1/speak", "{\"text\":\"hi\",\"voice\":\"x\"}", null },
            { "PUT", "/v1/rate", "{\"rate\":99}", null },
            { "PUT", "/v1/volume", "{}", null },
            { "POST", "/v1/policy/mute", "{\"minutes\":0}", null },
            { "GET", "/v1/status", null, "no-token" },
            { "GET", "/v1/status", null, "origin" },
            { "DELETE", "/v1/inbox/does-not-exist", null, null },
        };

        [Theory, Trait("Tier", "Goal"), Trait("Goal", "PRJ-18")]
        [MemberData(nameof(BadRequests))]
        public async Task Every_error_has_a_stable_code_and_a_plain_sentence(string method, string path, string? body, string? twist)
        {
            var request = twist switch
            {
                "no-token" => Req.Make(method, path, body, token: null),
                "origin" => Req.Make(method, path, body, origin: "https://example.com"),
                _ => Req.Make(method, path, body),
            };
            var r = await router.HandleAsync(request);
            Assert.InRange(r.Status, 400, 499);
            var error = JsonDocument.Parse(r.Json!).RootElement.GetProperty("error");
            Assert.Matches("^[a-z][a-z_]*$", error.GetProperty("code").GetString());
            string message = error.GetProperty("message").GetString()!;
            Assert.Matches(@"^\S.*[.!?]$", message);
            Assert.DoesNotContain("Exception", message);
            Assert.DoesNotContain("   at ", message);   // no stack traces
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-18")]
        public async Task An_internal_failure_is_a_plain_error_without_internals()
        {
            var crashing = new ApiRouter(CrashingHost.Create("System.NullReferenceException at Secret.Internal()"), new ApiSecurity(Req.Token, Req.Port));
            var r = await crashing.HandleAsync(Req.Make("POST", "/v1/speak", "{\"text\":\"hi\"}"));
            Assert.Equal(500, r.Status);
            var error = JsonDocument.Parse(r.Json!).RootElement.GetProperty("error");
            Assert.Matches("^[a-z][a-z_]*$", error.GetProperty("code").GetString());
            Assert.DoesNotContain("Secret", r.Json);
        }

        // ---- PRJ-19: the API only grows ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-19")]
        public async Task Requests_with_fields_the_app_does_not_know_still_work()
        {
            var r = await Send("POST", "/v1/speak", "{\"text\":\"hello\",\"fromTheFuture\":{\"a\":[1,2]},\"tone\":\"warm\",\"source\":\"x\"}");
            Assert.Equal(202, r.Status);
            Assert.Equal("hello", inner.LastSpeak!.Text);
            Assert.Equal(200, (await Send("PUT", "/v1/rate", "{\"rate\":1,\"unit\":\"sapi\"}")).Status);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-19")]
        public async Task Status_always_says_which_api_version_it_speaks()
        {
            var root = JsonDocument.Parse((await Send("GET", "/v1/status")).Json!).RootElement;
            Assert.True(root.GetProperty("apiVersion").GetInt32() >= 1);
        }

        // ---- PRJ-9: read text never reaches the log, nor the error a caller sees ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-9")]
        public async Task A_failing_request_logs_no_read_text_and_echoes_none_back()
        {
            string dir = Path.Combine(Path.GetTempPath(), "tts-goal-" + Guid.NewGuid().ToString("N"));
            string before = AppLog.Folder;
            AppLog.UseFolder(dir);
            try
            {
                const string secret = "diagnosis 4417 zebra";
                var crashing = new ApiRouter(CrashingHost.Create("failed while reading: " + secret), new ApiSecurity(Req.Token, Req.Port));
                var r = await crashing.HandleAsync(Req.Make("POST", "/v1/speak", JsonSerializer.Serialize(new { text = secret })));
                Assert.DoesNotContain("4417", r.Json);

                var bad = await crashing.HandleAsync(Req.Make("POST", "/v1/speak", "{\"text\":\"" + secret + "\" oops"));
                Assert.DoesNotContain("4417", bad.Json);

                string all = Directory.Exists(dir)
                    ? string.Concat(Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(File.ReadAllText))
                    : "";
                Assert.NotEmpty(all);   // the failure was logged...
                Assert.DoesNotContain("4417", all);   // ...without the text
            }
            finally
            {
                AppLog.UseFolder(before);
            }
        }

        // ---- PRJ-20: the core and the API know nothing about Windows ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-20")]
        public void Core_and_api_do_not_depend_on_windows_or_the_app()
        {
            string[] windowsOnly = { "PresentationFramework", "PresentationCore", "WindowsBase", "System.Windows.Forms", "Microsoft.Windows.SDK.NET", "TextToSpeech" };
            foreach (var assembly in new[] { typeof(ReadingController).Assembly, typeof(ApiRouter).Assembly })
            {
                var refs = assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();
                foreach (var bad in windowsOnly)
                {
                    Assert.DoesNotContain(bad, refs);   // "TextToSpeech" is the WPF app itself
                }
                string? framework = assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
                Assert.NotNull(framework);
                Assert.DoesNotContain("windows", framework!, StringComparison.OrdinalIgnoreCase);
            }
            // Dependencies point one way: the API uses Core, Core never uses the API.
            Assert.DoesNotContain(typeof(ReadingController).Assembly.GetReferencedAssemblies(), a => a.Name == typeof(ApiRouter).Assembly.GetName().Name);
        }
    }

    /// <summary>An <see cref="IReadingHost"/> whose every call throws an unexpected exception with the given message.</summary>
    public class CrashingHost : DispatchProxy
    {
        private string message = "";

        public static IReadingHost Create(string message)
        {
            var host = DispatchProxy.Create<IReadingHost, CrashingHost>();
            ((CrashingHost)(object)host).message = message;
            return host;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new InvalidOperationException(message);
    }
}

namespace TextToSpeech.Api.Tests.Goals
{
    /// <summary>PRJ-4: the app never decides what is a question; it pauses only where the caller said so.</summary>
    public class ProjectPauseGoalTests
    {
        private const string Questions = "Did the build pass? Should I ship it? What about the tests?\n\nHere is the rest of the message.";

        private static async Task<List<string>> ReadToTheEnd(HostRig rig)
        {
            var states = new List<string>();
            for (int i = 0; i < 50 && i < rig.Engine.Calls.Count; i++)
            {
                rig.Finish(i);
                states.Add((await rig.Host.GetStatusAsync()).State);
            }
            return states;
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-4")]
        public async Task Text_full_of_questions_reads_straight_through_when_the_caller_marked_no_pause()
        {
            var rig = new HostRig();
            await rig.Speak(Questions);
            var states = await ReadToTheEnd(rig);
            Assert.DoesNotContain("paused_at_pause", states);
            Assert.Contains(rig.Engine.Calls, c => c.Text.Contains("rest of the message"));
            Assert.Empty((await rig.Host.GetStatusAsync()).Pauses ?? Array.Empty<PauseDto>());
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-4")]
        public async Task A_pause_happens_exactly_where_the_caller_marked_it_and_nowhere_else()
        {
            var rig = new HostRig();
            await rig.Host.SpeakAsync(new SpeakRequest(Questions, "claude-code", null, null, null, null, null, null,
                Pauses: new[] { new PauseRequest("q1", "Ship it?", 0) }, PlayAll: false));

            await ReadToTheEnd(rig);
            Assert.Equal("paused_at_pause", (await rig.Host.GetStatusAsync()).State);
            Assert.DoesNotContain(rig.Engine.Calls, c => c.Text.Contains("rest of the message"));   // waiting, not reading on
            var pause = Assert.Single((await rig.Host.GetStatusAsync()).Pauses!);
            Assert.Equal("q1", pause.Id);
        }
    }
}
