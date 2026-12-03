using System.Net;
using TextToSpeech.Api.Relay;
using Xunit;

namespace TextToSpeech.Api.Tests
{
    public class RelayForwarderTests
    {
        private sealed class FakeHandler : HttpMessageHandler
        {
            public List<(Uri Uri, string Body, string? Auth)> Calls { get; } = new();
            public Func<Uri, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
            {
                Calls.Add((r.RequestUri!, await r.Content!.ReadAsStringAsync(ct), r.Headers.Authorization?.ToString()));
                return Respond(r.RequestUri!);
            }
        }

        private static SpeakRequest Speak(string text, bool question = false) =>
            new(text, "claude-code", null, null, null, null, null, null, Questions: question ? new[] { "ok?" } : null);
        private static SpeakResponse Resp() => new("s1", 1, "speaking", 0, false);

        [Fact]
        public async Task Forward_posts_text_with_token_and_session_id()
        {
            var h = new FakeHandler();
            var f = new RelayForwarder(new[] { new Uri("http://a:1/") }, "tok", new HttpClient(h));
            Assert.True(await f.ForwardAsync(Speak("hello", question: true), Resp()));
            var c = Assert.Single(h.Calls);
            Assert.Equal("http://a:1/v1/items", c.Uri.ToString());
            Assert.Equal("Bearer tok", c.Auth);
            Assert.Contains("\"id\":\"s1\"", c.Body);
            Assert.Contains("\"expectsReply\":true", c.Body);
        }

        [Fact]
        public async Task Falls_back_to_second_relay_when_first_fails()
        {
            var h = new FakeHandler { Respond = u => u.Host == "a" ? new HttpResponseMessage(HttpStatusCode.BadGateway) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") } };
            var f = new RelayForwarder(new[] { new Uri("http://a/"), new Uri("http://b/") }, "tok", new HttpClient(h));
            Assert.True(await f.ForwardAsync(Speak("x"), Resp()));
            Assert.Equal(new[] { "a", "b" }, h.Calls.Select(c => c.Uri.Host));
        }

        [Fact]
        public async Task Never_throws_when_all_relays_are_down()
        {
            var h = new FakeHandler { Respond = _ => throw new HttpRequestException("down") };
            var f = new RelayForwarder(new[] { new Uri("http://a/") }, "tok", new HttpClient(h));
            Assert.False(await f.ForwardAsync(Speak("x"), Resp()));
            Assert.Empty(await f.TakeRepliesAsync("claude-code"));
        }

        [Fact]
        public async Task Not_configured_does_nothing()
        {
            var h = new FakeHandler();
            var f = new RelayForwarder(Array.Empty<Uri>(), "", new HttpClient(h));
            Assert.False(f.Configured);
            Assert.False(await f.ForwardAsync(Speak("x"), Resp()));
            Assert.Empty(h.Calls);
        }

        [Fact]
        public async Task TakeReplies_parses_replies()
        {
            var h = new FakeHandler { Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"replies\":[{\"itemId\":\"s1\",\"replyId\":\"r\",\"text\":\"yes\",\"at\":1}]}") } };
            var f = new RelayForwarder(new[] { new Uri("http://a/") }, "tok", new HttpClient(h));
            var r = Assert.Single(await f.TakeRepliesAsync("claude-code", 5));
            Assert.Equal(("s1", "yes"), (r.ItemId, r.Text));
        }
    }
}
