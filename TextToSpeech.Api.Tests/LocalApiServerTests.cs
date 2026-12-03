using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TextToSpeech.Api;
using Xunit;

namespace TextToSpeech.Api.Tests
{
    /// <summary>Real loopback HTTP against the real listener, router and host (fake engine and fake app shell).</summary>
    public class LocalApiServerTests : IDisposable
    {
        private const string Token = "integration-test-token";
        private readonly HostRig rig = new();
        private readonly LocalApiServer server;
        private readonly HttpClient http = new();

        public LocalApiServerTests()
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

        // The events stream is served by the listener itself, not the router, so it has its own token check.
        [Fact]
        public async Task The_events_stream_needs_the_token()
        {
            using var anon = new HttpClient { BaseAddress = http.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
            using (var res = await anon.GetAsync("/v1/events", HttpCompletionOption.ResponseHeadersRead))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            }

            using var wrong = new HttpClient { BaseAddress = http.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
            wrong.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "nope");
            using (var res = await wrong.GetAsync("/v1/events", HttpCompletionOption.ResponseHeadersRead))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            }
        }

        [Fact]
        public async Task Speak_then_take_then_replace_round_trip()
        {
            var speak = await http.PostAsync("/v1/speak", Json("{\"text\":\"Build finished. Three tests failed. Parser broke.\",\"source\":\"test\"}"));
            Assert.Equal(HttpStatusCode.Accepted, speak.StatusCode);
            string id = JsonDocument.Parse(await speak.Content.ReadAsStringAsync()).RootElement.GetProperty("sessionId").GetString()!;
            rig.Finish(0);

            var take = await http.PostAsync($"/v1/sessions/{id}/take", Json("{}"));
            Assert.Equal(HttpStatusCode.OK, take.StatusCode);
            var taken = JsonDocument.Parse(await take.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal("Three tests failed. Parser broke.", taken.GetProperty("remainder").GetString());
            string handoff = taken.GetProperty("handoffId").GetString()!;

            var replace = await http.PostAsync($"/v1/sessions/{id}/replace", Json($"{{\"handoffId\":\"{handoff}\",\"text\":\"Fixed.\"}}"));
            Assert.Equal(HttpStatusCode.OK, replace.StatusCode);
            Assert.Equal("Fixed.", rig.Engine.Calls.Last().Text);

            var late = await http.PostAsync($"/v1/sessions/{id}/replace", Json($"{{\"handoffId\":\"{handoff}\",\"text\":\"Again.\"}}"));
            Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        }

        [Fact]
        public async Task Events_stream_sends_the_current_state_first_and_then_changes()
        {
            using var stream = await http.GetStreamAsync("/v1/events");
            using var reader = new StreamReader(stream);
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            string text = await ReadUntilAsync(reader, "event: state", cts.Token);
            Assert.Contains("\"state\":\"idle\"", text);

            await http.PostAsync("/v1/speak", Json("{\"text\":\"Hello there.\"}"));
            string later = await ReadUntilAsync(reader, "event: session-added", cts.Token);
            Assert.Contains("session-added", later);
        }

        private static async Task<string> ReadUntilAsync(StreamReader reader, string marker, CancellationToken token)
        {
            var sb = new StringBuilder();
            while (!token.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(token);
                if (line == null) break;
                sb.AppendLine(line);
                if (line.StartsWith(marker))
                {
                    // include the data line that follows the event line
                    sb.AppendLine(await reader.ReadLineAsync(token) ?? "");
                    return sb.ToString();
                }
            }
            throw new TimeoutException("never saw '" + marker + "'. Got: " + sb);
        }

        private async Task<NetworkStream> StallMidBodyAsync(TcpClient slow)
        {
            await slow.ConnectAsync(IPAddress.Loopback, server.Port);
            var stream = slow.GetStream();
            var head = Encoding.ASCII.GetBytes(
                $"POST /v1/speak HTTP/1.1\r\nHost: 127.0.0.1:{server.Port}\r\nAuthorization: Bearer {Token}\r\n" +
                "Content-Type: application/json\r\nContent-Length: 500\r\n\r\n{\"text\":\"par");
            await stream.WriteAsync(head);
            return stream;
        }

        [Fact]
        public async Task A_client_that_stalls_mid_body_does_not_block_others()
        {
            // Default read timeout (10 s): the stalled client still holds its connection while others ask.
            using var slow = new TcpClient();
            await StallMidBodyAsync(slow);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/v1/status")).StatusCode);
            Assert.True(sw.ElapsedMilliseconds < 2_000, $"status waited {sw.ElapsedMilliseconds} ms behind a stalled client");
            Assert.True(slow.Connected, "the stalled client should still be connected while status is answered");
            Assert.Empty(rig.Engine.Calls);
        }

        [Fact]
        public async Task A_client_that_stalls_mid_body_is_dropped_and_the_server_keeps_serving()
        {
            server.RequestReadTimeout = TimeSpan.FromMilliseconds(300);
            using var slow = new TcpClient();
            var stream = await StallMidBodyAsync(slow);

            // The server gives up on the stalled body and closes the connection instead of waiting forever.
            var buffer = new byte[256];
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            int read;
            try { read = await stream.ReadAsync(buffer, wait.Token); }
            catch (IOException) { read = 0; }
            Assert.Equal(0, read);

            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/v1/status")).StatusCode);
            Assert.Empty(rig.Engine.Calls);
        }

        [Fact]
        public void Start_falls_back_to_a_free_port_when_the_preferred_one_is_taken()
        {
            using var squatter = new TcpListener(IPAddress.Loopback, 0);
            squatter.Start();
            int taken = ((IPEndPoint)squatter.LocalEndpoint).Port;

            using var second = new LocalApiServer(rig.Host, Token, work => work());
            second.Start(taken);
            Assert.NotEqual(taken, second.Port);
            Assert.True(second.IsRunning);
        }
    }
}
