using System.IO;
using System.Text.Json;
using System.Windows.Input;

namespace TextToSpeech.Hotkeys
{
    /// <summary>User-configurable hotkeys, persisted as JSON in %AppData%\TextToSpeech\hotkeys.json.</summary>
    public class HotkeySettings
    {
        // Strings (not HotkeyBinding) so the JSON file is hand-editable, e.g. "Ctrl+Alt+R".
        /// <summary>Reads the selected text without showing the window.</summary>
        public string ReadSelection { get; set; } = "Alt+R";
        /// <summary>Reads the selected text and brings the window up (minimized again afterwards if it was hidden).</summary>
        public string ReadSelectionAndShow { get; set; } = "Ctrl+Alt+R";
        // GUESS: summon-window and region-select keep their original shortcuts.
        public string SummonWindow { get; set; } = "Ctrl+Alt+W";
        /// <summary>Read a screen region and bring the window up once the selection is done (minimized again afterwards if the app raised it).</summary>
        public string ReadRegion { get; set; } = "Ctrl+Alt+O";
        /// <summary>Read a screen region and leave the window wherever it is.</summary>
        public string ReadRegionQuiet { get; set; } = "Alt+O";
        /// <summary>Play / pause, from anywhere. Alt+Space normally opens a window's system menu; registered globally it takes that over while the app runs.</summary>
        public string PlayPause { get; set; } = "Alt+Space";
        /// <summary>Clears everything queued to read.</summary>
        public string ClearAll { get; set; } = "Alt+Delete";

        /// <summary>
        /// Voice reply: opens the reply box for the question a program is waiting on and starts Handy's recording; press it
        /// again to stop recording, and Handy pastes the words into the box.
        /// </summary>
        public string ReplyByVoice { get; set; } = "Ctrl+Alt+Space";

        /// <summary>Opens the inbox of reads kept during quiet hours (shows the window first).</summary>
        public string OpenInbox { get; set; } = "Ctrl+Alt+I";

        public static HotkeyBinding Default(string name) => name switch
        {
            nameof(ReadSelection) => new(ModifierKeys.Alt, Key.R),
            nameof(ReadSelectionAndShow) => new(ModifierKeys.Control | ModifierKeys.Alt, Key.R),
            nameof(SummonWindow) => new(ModifierKeys.Control | ModifierKeys.Alt, Key.W),
            nameof(ReadRegionQuiet) => new(ModifierKeys.Alt, Key.O),
            nameof(PlayPause) => new(ModifierKeys.Alt, Key.Space),
            nameof(ClearAll) => new(ModifierKeys.Alt, Key.Delete),
            nameof(ReplyByVoice) => new(ModifierKeys.Control | ModifierKeys.Alt, Key.Space),
            nameof(OpenInbox) => new(ModifierKeys.Control | ModifierKeys.Alt, Key.I),
            _ => new(ModifierKeys.Control | ModifierKeys.Alt, Key.O),
        };

        public HotkeyBinding GetReadSelection() => Resolve(ReadSelection, nameof(ReadSelection));
        public HotkeyBinding GetReadSelectionAndShow() => Resolve(ReadSelectionAndShow, nameof(ReadSelectionAndShow));
        public HotkeyBinding GetSummonWindow() => Resolve(SummonWindow, nameof(SummonWindow));
        public HotkeyBinding GetReadRegionQuiet() => Resolve(ReadRegionQuiet, nameof(ReadRegionQuiet));
        public HotkeyBinding GetPlayPause() => Resolve(PlayPause, nameof(PlayPause));
        public HotkeyBinding GetClearAll() => Resolve(ClearAll, nameof(ClearAll));
        public HotkeyBinding GetReplyByVoice() => Resolve(ReplyByVoice, nameof(ReplyByVoice));
        public HotkeyBinding GetOpenInbox() => Resolve(OpenInbox, nameof(OpenInbox));
        public HotkeyBinding GetReadRegion() => Resolve(ReadRegion, nameof(ReadRegion));

        private static HotkeyBinding Resolve(string text, string name) =>
            HotkeyBinding.TryParse(text, out var b) ? b : Default(name);

        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TextToSpeech", "hotkeys.json");

        public static HotkeySettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var loaded = JsonSerializer.Deserialize<HotkeySettings>(File.ReadAllText(FilePath)) ?? new();
                    loaded.FixOldDefaults();
                    return loaded;
                }
            }
            catch (JsonException ex)
            {
                // A corrupt file must not be silently overwritten by the next Save: keep a copy (unique name) and say so.
                global::TextToSpeech.Core.Diagnostics.AppLog.Warn("hotkeys.json is not valid JSON; using defaults and keeping a copy", ex);
                // Load never rewrites the file, so keep only the first copy rather than one per launch.
                bool alreadyKept = Directory.EnumerateFiles(Path.GetDirectoryName(FilePath)!, Path.GetFileName(FilePath) + ".*.bad").Any();
                if (!alreadyKept)
                try { File.Copy(FilePath, FilePath + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bad", overwrite: false); }
                catch (Exception copyEx) { global::TextToSpeech.Core.Diagnostics.AppLog.Warn("Could not keep a copy of the corrupt hotkeys.json: " + copyEx.GetType().Name); }
            }
            catch (Exception ex)
            {
                // Unreadable right now (for example another program has it open): defaults for this run, the file itself is left alone.
                global::TextToSpeech.Core.Diagnostics.AppLog.Warn("Could not read hotkeys.json; using defaults", ex);
            }
            return new();
        }

        /// <summary>
        /// Older builds saved Ctrl+Alt+R as the plain read-selection key, which now belongs to
        /// read-and-show. Put read-selection back to its default so the two never collide.
        /// </summary>
        public void FixOldDefaults()
        {
            if (GetReadSelection() == GetReadSelectionAndShow())
                ReadSelection = Default(nameof(ReadSelection)).ToString();
            // The voice reply key used to default to Ctrl+Alt+V and was saved with the other keys. Move that exact old default to
            // the new one (Ctrl+Alt+Space); any other key the user chose is left alone.
            if (string.Equals(ReplyByVoice?.Trim(), "Ctrl+Alt+V", StringComparison.OrdinalIgnoreCase))
                ReplyByVoice = Default(nameof(ReplyByVoice)).ToString();
        }

        // Relaxed escaping so '+' stays '+' (not +) and the file is easy to edit by hand.
        public static readonly JsonSerializerOptions WriteOptions = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public void Save()
        {
            try
            {
                global::TextToSpeech.Core.IO.AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, WriteOptions));
            }
            catch (Exception ex) { global::TextToSpeech.Core.Diagnostics.AppLog.Warn("Could not save hotkeys: " + ex.GetType().Name, ex); }
        }
    }
}
