using System.IO;
using TextToSpeech.Api.Arbitration;
using TextToSpeech.Core.IO;

namespace TextToSpeech.Shell
{
    /// <summary>What inbox.json holds: the reads kept during quiet hours, oldest first.</summary>
    internal sealed class InboxFile
    {
        public List<InboxItem> Items { get; set; } = new();
    }

    /// <summary>
    /// Saves the inbox as plain JSON in the app data folder (%LocalAppData%\TextToSpeech\inbox.json), through the same
    /// safe store as the settings: atomic writes, and a damaged file is kept as inbox.json.bad instead of being lost.
    /// Never throws: a failed load starts empty, a failed save is logged.
    /// </summary>
    internal static class InboxStorage
    {
        private static readonly JsonFileStore<InboxFile> Store = new(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TextToSpeech", "inbox.json"));

        public static IReadOnlyList<InboxItem> Load()
        {
            try { return Store.Load().Items; }
            catch (Exception ex)
            {
                global::TextToSpeech.Core.Diagnostics.AppLog.Warn("Could not read the inbox file", ex);
                return Array.Empty<InboxItem>();
            }
        }

        public static void Save(IReadOnlyList<InboxItem> items)
        {
            try { Store.Save(new InboxFile { Items = items.ToList() }); }
            catch (Exception ex) { global::TextToSpeech.Core.Diagnostics.AppLog.Warn("Could not save the inbox file", ex); }
        }
    }
}
