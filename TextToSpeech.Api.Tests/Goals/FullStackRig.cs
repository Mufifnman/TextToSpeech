using System.Text.Json;
using TextToSpeech.Api;
using TextToSpeech.Api.Arbitration;
using TextToSpeech.Core.Reading;

namespace TextToSpeech.Api.Tests.Goals
{
    /// <summary>
    /// The whole API stack as the app wires it (LocalApiService): router -> arbitration -> reading host -> reading
    /// controller -> engine. Only the edges are fakes: a scripted engine (no audio), a fake machine (clock, headphones,
    /// windows) and a fake app (voices, filters). Goal tests drive it through HTTP-shaped requests only, so they
    /// survive a redesign of everything in between.
    /// </summary>
    internal sealed class FullStackRig
    {
        public ScriptedEngine Engine { get; } = new();
        public FakeApp App { get; } = new();
        public FakeProbe Probe { get; } = new();
        public ReadPolicy Policy { get; set; } = new();
        public ReadingDocument Document { get; } = new();
        public ReadingController Reading { get; }
        public ReadingHost Host { get; }
        public ArbitratedHost Agents { get; }
        public ApiRouter Router { get; }
        public List<IReadOnlyList<InboxItem>> Saves { get; } = new();

        public FullStackRig(IEnumerable<InboxItem>? savedInbox = null)
        {
            Reading = new ReadingController(Document, _ => Engine, delay: (_, _) => Task.CompletedTask);
            Host = new ReadingHost(Reading, App, new SessionStore(() => Probe.Now), () => Probe.Now);
            var inbox = new QuietInbox(savedInbox, items => Saves.Add(items), () => Probe.Now);
            Agents = new ArbitratedHost(Host, Probe, () => Policy, null, inbox);
            Host.Event += e => { if (e.Type == "finished") Agents.OnReadingFinished(); };
            Router = new ApiRouter(Agents, new ApiSecurity(Req.Token, Req.Port));
        }

        /// <summary>Sets quiet hours to a window around the fake clock's local time (any time zone).</summary>
        public FullStackRig QuietNow()
        {
            var local = Probe.Clock.ToLocalTime().DateTime;
            Policy = Policy with { QuietFrom = local.AddHours(-1).ToString("HH:mm"), QuietTo = local.AddHours(1).ToString("HH:mm") };
            return this;
        }

        public Task<ApiResponse> Send(string method, string path, string? body = null) => Router.HandleAsync(Req.Make(method, path, body));

        public Task<ApiResponse> Send(string method, string path, object body) =>
            Send(method, path, JsonSerializer.Serialize(body, ApiJson.Options));

        public static JsonElement Json(ApiResponse r) => JsonDocument.Parse(r.Json!).RootElement;

        public async Task<JsonElement> Status() => Json(await Send("GET", "/v1/status"));

        public async Task<JsonElement> Inbox() => Json(await Send("GET", "/v1/inbox"));

        public async Task<int> InboxCount() => (await Inbox()).GetProperty("count").GetInt32();

        /// <summary>Texts the engine was asked to speak, in order.</summary>
        public IReadOnlyList<string> Spoken => Engine.Calls.Select(c => c.Text).ToList();

        /// <summary>Lets the engine finish every call in flight until nothing new starts (reading runs to its end or a pause).</summary>
        public void FinishAll(int max = 200)
        {
            for (int guard = 0; guard < max; guard++)
            {
                var open = Engine.Calls.FirstOrDefault(c => !c.Done.Task.IsCompleted);
                if (open == null) return;
                open.Done.TrySetResult();
            }
        }

        public static object Agent(string id, string label = "Claude") => new { id, label, titleHint = label + " window" };
    }
}
