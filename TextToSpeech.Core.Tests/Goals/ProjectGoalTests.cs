using System.Diagnostics;
using TextToSpeech.Core.Diagnostics;
using TextToSpeech.Core.IO;
using TextToSpeech.Core.Reading;
using TextToSpeech.Speech;

// GOAL tests for the project's purpose and lasting promises (docs/goals/project.md, ids PRJ-n; the principles are in
// docs/design/project-principles.md). They use only the public surface of Core (the reading controller, the document,
// the file store and the log), never its internals, so they stay valid after a redesign.
// Do not change or weaken one without discussing the goal first (docs/goals/README.md).
namespace TextToSpeech.Core.Tests.Goals
{
    public class ProjectGoalTests
    {
        private static readonly VoiceInfo Neural = new("neural:goal", "Neural Goal", "Neural", IsNeural: true);
        private static readonly VoiceInfo Safe = new("safe:goal", "Safe Voice", "Windows", IsNeural: false);

        private sealed class Rig
        {
            public ReadingDocument Document { get; } = new();
            public FakeEngine Engine { get; } = new();
            public FakeEngine SafeEngine { get; } = new();
            public List<string> Notices { get; } = new();
            public ReadingController Reading { get; }

            public Rig(string text, VoiceInfo? voice = null)
            {
                Reading = new ReadingController(Document, v => v?.Id == Safe.Id ? SafeEngine : Engine,
                    fallbackVoice: () => Safe, delay: (_, _) => Task.CompletedTask)
                {
                    Voice = voice ?? Neural,
                };
                Reading.Notice += Notices.Add;
                Document.Append(text);
            }
        }

        // ---- PRJ-1: Stop works at any time, within 250 ms, however busy synthesis is ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-1")]
        public void Stop_takes_effect_within_250_ms_while_the_engine_is_still_busy()
        {
            var rig = new Rig("A long sentence the engine is still busy making. Another one after it.");
            rig.Reading.Play();
            Assert.True(rig.Reading.IsPlaying);

            var clock = Stopwatch.StartNew();
            rig.Reading.Pause();   // Stop and pause are the same command for the reader
            clock.Stop();

            Assert.True(clock.ElapsedMilliseconds < 250, $"Stop took {clock.ElapsedMilliseconds} ms");
            Assert.True(rig.Engine.Calls[0].Cancelled, "the engine was not told to stop");
            Assert.False(rig.Reading.IsPlaying);
            Assert.Single(rig.Engine.Calls);   // nothing new started speaking
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-1")]
        public void Clear_stops_speech_at_once_too()
        {
            var rig = new Rig("Something being read. And more.");
            rig.Reading.Play();
            var clock = Stopwatch.StartNew();
            rig.Reading.Clear();
            Assert.True(clock.ElapsedMilliseconds < 250, $"Clear took {clock.ElapsedMilliseconds} ms");
            Assert.True(rig.Engine.Calls[0].Cancelled);
            Assert.False(rig.Reading.IsSpeaking);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-1")]
        public void A_late_finish_from_the_stopped_sentence_does_not_restart_reading()
        {
            var rig = new Rig("First sentence. Second sentence.");
            rig.Reading.Play();
            rig.Reading.Pause();
            rig.Engine.Finish(0);   // the engine reports the old sentence done after the stop
            Assert.False(rig.Reading.IsPlaying);
            Assert.Single(rig.Engine.Calls);
        }

        // ---- PRJ-10: pause resumes at the same word ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-10")]
        public void Play_after_pause_carries_on_from_the_word_being_spoken()
        {
            var rig = new Rig("One two three four five six.");
            rig.Reading.Play();
            rig.Engine.Calls[0].OnWord!(new WordBoundary("One two three ".Length, 4));   // "four" is being spoken
            rig.Reading.Pause();
            rig.Reading.Play();

            Assert.Equal(2, rig.Engine.Calls.Count);
            Assert.StartsWith("four", rig.Engine.Calls[1].Text);
        }

        // ---- PRJ-13: a failing voice falls back and says so once ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-13")]
        public void A_failing_voice_falls_back_keeps_reading_and_tells_the_user_once()
        {
            var rig = new Rig("First sentence. Second sentence. Third sentence.");
            rig.Engine.FailNext = new InvalidOperationException("model file missing");
            rig.Reading.Play();

            // The same sentence is read with the working voice instead of going silent.
            Assert.Single(rig.SafeEngine.Calls);
            Assert.Contains("First", rig.SafeEngine.Calls[0].Text);
            var notice = Assert.Single(rig.Notices);
            Assert.Contains(Safe.DisplayName, notice);   // names what is used now

            // Reading carries on with the working voice, without telling the user again.
            rig.SafeEngine.Finish(0);
            Assert.Equal(2, rig.SafeEngine.Calls.Count);
            Assert.Contains("Second", rig.SafeEngine.Calls[1].Text);
            Assert.Single(rig.Notices);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-13")]
        public void When_no_voice_works_the_user_is_told_and_reading_stops_instead_of_hanging()
        {
            var rig = new Rig("Only sentence.", voice: Safe);
            rig.SafeEngine.FailNext = new InvalidOperationException("audio device gone");
            rig.Reading.Play();
            Assert.Single(rig.Notices);
            Assert.False(rig.Reading.IsSpeaking);
        }

        // ---- PRJ-14: never lose what the user made or chose ----

        public sealed class Prefs
        {
            public int Rate { get; set; } = 4;
            public string Voice { get; set; } = "default";
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-14")]
        public void An_unreadable_settings_file_is_kept_and_the_app_starts_with_defaults()
        {
            string dir = TempDir();
            string path = Path.Combine(dir, "settings.json");
            const string original = "{ \"Rate\": 7, \"Voice\": \"Ava\" ,,, this is broken";
            File.WriteAllText(path, original);

            var store = new JsonFileStore<Prefs>(path);
            var loaded = store.Load();
            Assert.Equal(4, loaded.Rate);   // defaults, no crash
            Assert.NotNull(store.LastProblem);

            store.Save(new Prefs { Rate = 2 });   // the app saves new settings afterwards
            Assert.Contains(Directory.GetFiles(dir), f => File.ReadAllText(f) == original);   // the user's file is still somewhere
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-14")]
        public void With_no_settings_at_all_the_app_starts_with_defaults()
        {
            var store = new JsonFileStore<Prefs>(Path.Combine(TempDir(), "missing", "settings.json"));
            var loaded = store.Load();
            Assert.Equal(4, loaded.Rate);
            Assert.Null(store.LastProblem);
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-14")]
        public void Settings_round_trip_and_a_newer_file_is_not_lost_by_an_older_app()
        {
            string dir = TempDir();
            string path = Path.Combine(dir, "settings.json");
            const string newer = "{ \"version\": 9, \"Rate\": 6, \"Voice\": \"Ava\", \"FutureThing\": true }";
            File.WriteAllText(path, newer);

            var store = new JsonFileStore<Prefs>(path, currentVersion: 1);
            var loaded = store.Load();
            Assert.Equal(6, loaded.Rate);   // what it understands is kept
            store.Save(loaded);
            Assert.Contains(Directory.GetFiles(dir), f => File.ReadAllText(f) == newer);   // the newer file is kept whole
            Assert.Equal(6, new JsonFileStore<Prefs>(path).Load().Rate);
        }

        // ---- PRJ-24: bounded on disk however long it runs ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-24")]
        public void The_log_stays_bounded_however_much_is_written()
        {
            string dir = TempDir();
            var log = new RollingLog(dir, maxBytes: 4_000, keep: 2);
            for (int i = 0; i < 5_000; i++)
            {
                log.Write("INFO", "event number " + i + " with some padding to make the line longer");
            }
            var files = Directory.GetFiles(dir);
            long total = files.Sum(f => new FileInfo(f).Length);
            Assert.True(files.Length <= 3, $"{files.Length} log files");
            Assert.True(total <= 3 * 4_000 + 1_000, $"{total} bytes of log");
        }

        // ---- PRJ-23: the repo explains itself ----

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-23")]
        public void The_readme_says_how_to_build_test_and_run_and_links_the_maps()
        {
            string root = RepoRoot();
            string readme = File.ReadAllText(Path.Combine(root, "README.md"));
            Assert.Contains("dotnet build", readme);
            Assert.Contains("dotnet test", readme);
            Assert.Contains("dotnet run", readme);
            Assert.Contains("docs/architecture.md", readme);
            Assert.Contains("docs/testing.md", readme);
            Assert.True(File.Exists(Path.Combine(root, "docs", "architecture.md")));
            Assert.True(File.Exists(Path.Combine(root, "docs", "testing.md")));
        }

        internal static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "TextToSpeech.sln"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("Repo root (TextToSpeech.sln) not found above " + AppContext.BaseDirectory);
        }

        internal static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "tts-goal-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>PRJ-9: read text never reaches the log. Kept in its own class: it points the app-wide log at a temp folder.</summary>
    public class ProjectPrivacyGoalTests
    {
        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-9")]
        public void Read_text_is_not_written_to_the_log_even_when_speech_fails_with_it_in_the_error()
        {
            string dir = ProjectGoalTests.TempDir();
            string before = AppLog.Folder;
            AppLog.UseFolder(dir);
            try
            {
                const string secret = "my bank PIN is 4417 zebra";
                var voice = new VoiceInfo("n", "N", "Neural", IsNeural: true);
                var safe = new VoiceInfo("s", "S", "Windows", IsNeural: false);
                var neural = new FakeEngine { FailNext = new InvalidOperationException("could not say: " + secret) };
                var fallback = new FakeEngine { FailNext = new InvalidOperationException("could not say: " + secret) };
                var doc = new ReadingDocument();
                doc.Append(secret + ".");
                var reading = new ReadingController(doc, v => v?.IsNeural == true ? neural : fallback, () => safe,
                    delay: (_, _) => Task.CompletedTask) { Voice = voice };
                reading.Play();

                string all = string.Concat(Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
                Assert.NotEmpty(all);   // the failures were logged...
                Assert.DoesNotContain("4417", all);   // ...without the text
            }
            finally
            {
                AppLog.UseFolder(before);
            }
        }
    }
}
