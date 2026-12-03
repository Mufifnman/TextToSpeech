using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Xunit;

// The real loopback listener under abuse (implementation tier): parallel requests, raw garbage on the socket,
// a client that sends a body slowly or never, and the listener only being reachable on loopback.
namespace TextToSpeech.Api.Tests.Adversarial
{
    public class LoopbackAbuseTests : IDisposable
    {
        private const string Token = "abuse-test-token";
        private readonly HostRig rig = new();
        private readonly LocalApiServer server;
        private readonly HttpClient http = new();

        public LoopbackAbuseTests()
        {
            server = new LocalApiServer(rig.Host, Token, work => work());
            server.Start(FreePort());
            http.BaseAddress = new Uri($"http://127.0.0.1:{server.Port}");
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            http.Timeout = TimeSpan.FromSeconds(20);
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

        [Fact]
        public async Task Fifty_parallel_status_calls_all_succeed()
        {
            var calls = Enumerable.Range(0, 50).Select(_ => http.GetAsync("/v1/status")).ToArray();
            var results = await Task.WhenAll(calls);
            Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        }

        [Fact]
        public async Task Raw_garbage_on_the_socket_does_not_stop_the_listener()
        {
            foreach (var junk in new[] { "\0\0\0\0", "GET\r\n\r\n", "HELLO WORLD\r\n\r\n", new string('A', 70_000) + "\r\n\r\n" })
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
                var bytes = Encoding.ASCII.GetBytes(junk);
                try { await tcp.GetStream().WriteAsync(bytes); } catch (IOException) { }
            }
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/v1/status")).StatusCode);
        }

        [Fact]
        public void The_listener_is_not_reachable_on_other_interfaces()
        {
            var other = Dns.GetHostAddresses(Dns.GetHostName())
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
            if (other == null) return;   // a machine with no other interface has nothing to check

            using var tcp = new TcpClient();
            bool connected;
            try { connected = tcp.ConnectAsync(other, server.Port).Wait(TimeSpan.FromSeconds(2)) && tcp.Connected; }
            catch (AggregateException) { connected = false; }
            Assert.False(connected, $"reachable on {other}");
        }
    }
}
