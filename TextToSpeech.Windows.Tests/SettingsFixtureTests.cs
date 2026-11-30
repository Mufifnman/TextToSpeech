using System.IO;
using System.Text.Json;
using TextToSpeech.Core.IO;
using TextToSpeech.Hotkeys;
using Xunit;

namespace TextToSpeech.Windows.Tests
{
    /// <summary>
    /// Settings files as earlier versions of the app wrote them (shapes taken from git history), loaded by this version
    /// (implementation tier). The user's choices must survive; new settings get their defaults. Uses a temp folder only,
    /// never the real settings.
    /// </summary>
    public class SettingsFixtureTests : IDisposable
    {
        private readonly string dir = Path.Combine(Path.GetTempPath(), "tts-settings-" + Guid.NewGuid().ToString("N"));
        private string PathFor(string name) => Path.Combine(dir, name);

        public SettingsFixtureTests() => Directory.CreateDirectory(dir);
        public void Dispose() { try { Directory.Delete(dir, true); } catch (IOException) { } }

        private AppSettings LoadFixture(string json)
        {
            File.WriteAllText(PathFor("settings.json"), json);
            return new JsonFileStore<AppSettings>(PathFor("settings.json")).Load();
        }

        [Fact]
        public void The_first_version_file_keeps_voice_and_rate_and_gets_every_new_default()
        {
            // 9d0ff50: VoiceId and Rate only, no version field.
            var s = LoadFixture("{\"VoiceId\":\"sapi:Zira\",\"Rate\":-3}");
            Assert.Equal("sapi:Zira", s.VoiceId);
            Assert.Equal(-3, s.Rate);
            Assert.Equal(100, s.Volume);
            Assert.False(s.ApiEnabled);                // the door stays closed for people upgrading
            Assert.True(s.AgentReadingEnabled);
            Assert.Equal("", s.AgentQuietFrom);
            Assert.Equal(0, s.AgentInboxExpiryDays);   // inbox items kept until played or dismissed
            Assert.True(s.AgentInboxOnDisk);
        }

        [Fact]
        public void A_mid_history_file_keeps_every_choice_it_holds()
        {
            // 5432d90 shape: popup, tray and API settings, no agent settings yet.
            var s = LoadFixture("""
                {
                  "VoiceId": "neural:kokoro:af_heart",
                  "Rate": 2,
                  "Volume": 85,
                  "WindowOpacity": 0.8,
                  "SentenceGapMs": 450,
                  "PopupOpacity": 0.6,
                  "ExpandedSections": ["Voice", "Popup"],
                  "OcrEngine": "Tesseract",
                  "AutoShowWhilePlaying": true,
                  "ShowReadingPopup": false,
                  "PopupAutoHide": false,
                  "PopupKeepOpenWhenPaused": false,
                  "AutoClearAfterReading": false,
                  "AutoClearDelaySeconds": 12,
                  "ShowPopupWhenWindowUnfocused": true,
                  "PopupMaxWidth": 600,
                  "PopupMaxHeight": 300,
                  "PopupTextSize": 18,
                  "CloseToTray": false,
                  "StartWithWindows": true,
                  "ApiEnabled": true,
                  "ApiPort": 50000,
                  "TrayHintShown": true
                }
                """);
            Assert.Equal("neural:kokoro:af_heart", s.VoiceId);
            Assert.Equal(85, s.Volume);
            Assert.Equal(450, s.SentenceGapMs);
            Assert.Equal(new[] { "Voice", "Popup" }, s.ExpandedSections);
            Assert.Equal(OcrOptions.Tesseract, s.GetOcrOption());
            Assert.False(s.ShowReadingPopup);
            Assert.Equal(12, s.AutoClearDelaySeconds);
            Assert.False(s.CloseToTray);
            Assert.True(s.ApiEnabled);
            Assert.Equal(50000, s.ApiPort);
            Assert.True(s.TrayHintShown);
            Assert.Equal("next", s.AgentFocusMode);    // added later: default
        }

        [Fact]
        public void An_old_file_saved_again_keeps_its_values_and_gains_a_version()
        {
            File.WriteAllText(PathFor("settings.json"), "{\"VoiceId\":\"v\",\"Rate\":7}");
            var store = new JsonFileStore<AppSettings>(PathFor("settings.json"));
            var s = store.Load();
            store.Save(s);
            var node = JsonDocument.Parse(File.ReadAllText(PathFor("settings.json"))).RootElement;
            Assert.Equal(1, node.GetProperty("version").GetInt32());
            Assert.Equal("v", node.GetProperty("VoiceId").GetString());
            Assert.Equal(7, node.GetProperty("Rate").GetInt32());
            Assert.False(node.TryGetProperty("PathOverride", out _));
        }

        [Fact]
        public void A_file_from_a_newer_version_is_read_and_backed_up_before_it_is_overwritten()
        {
            const string newer = "{\"version\":9,\"VoiceId\":\"future\",\"Rate\":1,\"SomethingNew\":{\"x\":1}}";
            File.WriteAllText(PathFor("settings.json"), newer);
            var store = new JsonFileStore<AppSettings>(PathFor("settings.json"));
            var s = store.Load();
            Assert.Equal("future", s.VoiceId);
            store.Save(s);
            Assert.Equal(newer, File.ReadAllText(PathFor("settings.json.v9.bak")));
        }

        [Theory]
        [InlineData("{\"VoiceId\":")]
        [InlineData("[]")]
        [InlineData("{\"Rate\":\"fast\"}")]
        [InlineData("\0\0\0")]
        public void A_corrupt_file_gives_defaults_and_keeps_a_copy(string json)
        {
            var s = LoadFixture(json);
            Assert.Equal(4, s.Rate);
            Assert.Equal(json, File.ReadAllText(PathFor("settings.json.bad")));
        }

        [Theory]
        [InlineData("off", "off")]
        [InlineData("announce", "announce")]
        [InlineData("reply", "reply")]
        [InlineData("nonsense", "off")]
        public void Old_or_hand_edited_agent_values_map_to_safe_policy(string autoRead, string expected)
        {
            var s = new AppSettings { AgentAutoRead = autoRead, AgentFocusMode = "weird", AgentPendingExpiryMinutes = -5, AgentQuietFrom = "  " };
            var p = s.ToReadPolicy();
            Assert.Equal(expected, p.AutoRead);
            Assert.Equal("next", p.FocusMode);
            Assert.Equal(0, p.PendingExpiryMinutes);
            Assert.Null(p.QuietFrom);
        }

        [Fact]
        public void An_old_hotkeys_file_with_the_old_reply_key_moves_over_and_keeps_the_rest()
        {
            var h = JsonSerializer.Deserialize<HotkeySettings>(
                "{\"ReadSelection\":\"Ctrl+Shift+F9\",\"ReplyByVoice\":\"Ctrl+Alt+V\",\"PlayPause\":\"Alt+P\"}")!;
            h.FixOldDefaults();
            Assert.Equal("Ctrl+Shift+F9", h.ReadSelection);
            Assert.Equal("Alt+P", h.PlayPause);
            Assert.Equal("Ctrl+Alt+Space", h.ReplyByVoice);
            Assert.Equal("Ctrl+Alt+I", h.OpenInbox);   // added later: default
        }

        [Fact]
        public void A_user_chosen_reply_key_is_never_moved()
        {
            var h = JsonSerializer.Deserialize<HotkeySettings>("{\"ReplyByVoice\":\"Ctrl+Shift+R\"}")!;
            h.FixOldDefaults();
            Assert.Equal("Ctrl+Shift+R", h.ReplyByVoice);
        }

        [Fact]
        public void An_old_filters_file_keeps_the_filters_the_user_switched_off()
        {
            File.WriteAllText(PathFor("filters.json"), "{\"Disabled\":[\"wikipedia\",\"ahit\"]}");
            var f = new JsonFileStore<FilterSettings>(PathFor("filters.json")).Load();
            Assert.False(f.IsEnabled("wikipedia"));
            Assert.False(f.IsEnabled("ahit"));
            Assert.True(f.IsEnabled("author-year"));
            Assert.True(f.IsEnabled("a-filter-added-later"));   // new filters are on
        }
    }
}
