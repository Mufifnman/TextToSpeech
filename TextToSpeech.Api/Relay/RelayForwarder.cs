using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace TextToSpeech.Api.Relay
{
    /// <summary>
    /// Sends the app's reads to the relay server (relay/ in the repo) so the iPhone can list them, and collects the
    /// replies the phone sends back. Tries each relay URL in order, so either machine alone is enough. Never throws on
    /// network trouble: a down relay must not affect local reading (principle: the listener's flow is never interrupted).
    /// </summary>
    public sealed class RelayForwarder
    {
        private readonly IReadOnlyList<Uri> _relays;
        private readonly string _token;
        private readonly HttpClient _http;

        public RelayForwarder(IEnumerable<Uri> relays, string token, HttpClient? http = null)
        {
            _relays = relays.ToList();
            _token = token;
            _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        }

        public bool Configured => _relays.Count > 0 && !string.IsNullOrEmpty(_token);

        /// <summary>Posts one read. The session id doubles as the item id, so a retry never duplicates it.</summary>
        public async Task<bool> ForwardAsync(SpeakRequest request, SpeakResponse response, CancellationToken ct = default)
        {
            if (!Configured || string.IsNullOrWhiteSpace(request.Text)) return false;
            var body = JsonSerializer.Serialize(new
            {
                id = response.SessionId,
                text = request.Text,
                source = request.Source ?? request.Agent?.Label ?? "unknown",
                expectsReply = request.Pauses is { Count: > 0 } || request.Questions is { Count: > 0 },
            });
            return await SendAsync("v1/items", body, ct) != null;
        }

        /// <summary>Collects replies the phone sent for this source. Long-polls up to waitSeconds. Empty on any failure.</summary>
        public async Task<IReadOnlyList<RelayReply>> TakeRepliesAsync(string source, int waitSeconds = 0, CancellationToken ct = default)
        {
            var json = await SendAsync("v1/replies/take", JsonSerializer.Serialize(new { source, waitSeconds }), ct);
            if (json == null) return Array.Empty<RelayReply>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                var list = new List<RelayReply>();
                foreach (var r in doc.RootElement.GetProperty("replies").EnumerateArray())
                    list.Add(new RelayReply(r.GetProperty("itemId").GetString() ?? "", r.GetProperty("text").GetString() ?? ""));
                return list;
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return Array.Empty<RelayReply>();
            }
        }

        private async Task<string?> SendAsync(string path, string json, CancellationToken ct)
        {
            foreach (var baseUri in _relays)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, path))
                    {
                        Content = new StringContent(json, Encoding.UTF8, "application/json"),
                    };
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                    using var res = await _http.SendAsync(req, ct);
                    if (res.IsSuccessStatusCode) return await res.Content.ReadAsStringAsync(ct);
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException && !ct.IsCancellationRequested)
                {
                    // try the next relay
                }
            }
            return null;
        }
    }

    public sealed record RelayReply(string ItemId, string Text);
}
