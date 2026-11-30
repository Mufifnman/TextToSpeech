using System.Diagnostics;
using TextToSpeech.Core.Reading;
using TextToSpeech.Speech;

// Adversarial tests (implementation tier): storms of user commands, hung engines, late events and out-of-range input.
// They pin invariants rather than exact sequences, so they survive most refactors of the controller.
namespace TextToSpeech.Core.Tests.Adversarial
{
    /// <summary>An engine whose calls never finish and ignore cancellation, like a hung native call.</summary>
    internal sealed class HungEngine : ISpeechEngine
    {
        public int Calls;
        public string Name => "Hung";
        public IReadOnlyList<VoiceInfo> GetVoices() => Array.Empty<VoiceInfo>();
        public Task SpeakAsync(string text, VoiceInfo? voice, int rate, Action<WordBoundary>? onWord, CancellationToken cancellationToken)
        {
            Calls++;
            return new TaskCompletionSource().Task;   // never completes, never observes the token
        }
        public bool IsPaused => false;
        public void Pause() { }
        public void Resume() { }
        public void SetVolume(int percent) { }
        public void SetRate(int rate) { }
        public void Prewarm(VoiceInfo? voice) { }
        public void SetUpcoming(IReadOnlyList<string> texts, VoiceInfo? voice, int rate) { }
        public void ClearUpcoming() { }
        public void Dispose() { }
    }

    public class ReadingControllerStormTests
    {
        private static string Sentences(int n) => string.Join(" ", Enumerable.Range(1, n).Select(i => $"Sentence number {i} is here."));

        private static (ReadingController C, ReadingDocument D, FakeEngine E) Make(string text)
        {
            var doc = new ReadingDocument();
            var engine = new FakeEngine();
            var c = new ReadingController(doc, _ => engine, delay: (_, _) => Task.CompletedTask);
            doc.Append(text);
            return (c, doc, engine);
        }

        private static int Live(FakeEngine e) => e.Calls.Count(c => !c.Done.Task.IsCompleted);

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(42)]
        [InlineData(1234)]
        public void A_random_storm_of_commands_never_has_two_live_utterances_and_never_throws(int seed)
        {
            var rnd = new Random(seed);
            var (c, doc, e) = Make(Sentences(30));
            for (int step = 0; step < 2_000; step++)
            {
                switch (rnd.Next(14))
                {
                    case 0: c.Play(); break;
                    case 1: c.Pause(); break;
                    case 2: c.TogglePlayPause(); break;
                    case 3: c.Skip(); break;
                    case 4: c.Rewind(); break;
                    case 5: if (doc.Count > 0) c.JumpTo(rnd.Next(doc.Count), rnd.Next(5)); break;
                    case 6: c.PlayRange(rnd.Next(-2, doc.Count + 2), rnd.Next(-2, doc.Count + 2)); break;
                    case 7: if (rnd.Next(10) == 0) { c.Clear(); doc.Append(Sentences(rnd.Next(1, 10))); } break;
                    case 8: c.Interrupt(); break;
                    case 9:
                        var open = e.Calls.LastOrDefault(x => !x.Done.Task.IsCompleted);
                        open?.Done.TrySetResult();
                        break;
                    case 10:
                        // a late or current word report, from any call, at any offset
                        if (e.Calls.Count > 0) e.Calls[rnd.Next(e.Calls.Count)].OnWord?.Invoke(new WordBoundary(rnd.Next(-5, 80), 1));
                        break;
                    case 11: doc.Append("Added " + step + "."); break;
                    case 12: c.ContinueFromPause(); break;
                    case 13: c.PlayAll = !c.PlayAll; break;
                }
                Assert.True(Live(e) <= 1, $"step {step}: {Live(e)} utterances live at once");
                Assert.InRange(doc.Position.Sentence, 0, doc.Count);
                if (!c.IsSpeaking) Assert.Equal(0, Live(e));
            }
        }

        [Fact]
        public void Pause_and_clear_return_at_once_even_when_the_engine_is_hung()
        {
            var doc = new ReadingDocument();
            var hung = new HungEngine();
            var c = new ReadingController(doc, _ => hung, delay: (_, _) => Task.CompletedTask);
            doc.Append(Sentences(5));
            c.Play();

            var sw = Stopwatch.StartNew();
            c.Pause();
            Assert.False(c.IsPlaying);
            c.Play();
            c.Clear();
            sw.Stop();
            Assert.True(sw.ElapsedMilliseconds < 250, $"took {sw.ElapsedMilliseconds} ms");
            Assert.False(c.IsSpeaking);
            Assert.Equal(0, doc.Count);
        }

        [Fact]
        public void A_hundred_stop_play_cycles_with_a_hung_engine_stay_fast_and_consistent()
        {
            var doc = new ReadingDocument();
            var hung = new HungEngine();
            var c = new ReadingController(doc, _ => hung, delay: (_, _) => Task.CompletedTask);
            doc.Append(Sentences(5));
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 100; i++)
            {
                c.Play();
                Assert.True(c.IsPlaying);
                c.Pause();
                Assert.False(c.IsPlaying);
            }
            Assert.True(sw.ElapsedMilliseconds < 500, $"took {sw.ElapsedMilliseconds} ms");
            Assert.Equal(0, doc.Position.Sentence);   // never moved on: nothing was ever finished
        }

        [Fact]
        public void Word_reports_after_clear_or_jump_do_not_move_the_highlight()
        {
            var (c, doc, e) = Make(Sentences(5));
            c.Play();
            var old = e.Calls[0];
            c.JumpTo(3, 0);
            old.OnWord!(new WordBoundary(10, 3));   // the cancelled first sentence reports late
            Assert.Equal(3, doc.Position.Sentence);
            Assert.Equal(-1, doc.SpokenWord);

            c.Clear();
            e.Calls[^1].OnWord!(new WordBoundary(5, 1));
            Assert.Equal(0, doc.Count);
        }

        [Fact]
        public void A_late_finish_of_a_cancelled_utterance_does_not_skip_a_sentence()
        {
            var (c, doc, e) = Make(Sentences(5));
            c.Play();
            var first = e.Calls[0];
            c.Pause();
            first.Done.TrySetResult();   // finished anyway (engines can race the cancel)
            Assert.Equal(0, doc.Position.Sentence);
            c.Play();
            Assert.Equal("Sentence number 1 is here.", e.Calls[^1].Text);
        }

        [Theory]
        [InlineData(-1, 0)]
        [InlineData(999, 0)]
        [InlineData(0, -5)]
        [InlineData(2, 999)]
        [InlineData(int.MaxValue, int.MaxValue)]
        public void Jumping_out_of_range_never_throws_and_leaves_a_valid_position(int sentence, int word)
        {
            var (c, doc, _) = Make(Sentences(3));
            var ex = Record.Exception(() => c.JumpTo(sentence, word));
            Assert.Null(ex);
            Assert.InRange(doc.Position.Sentence, 0, doc.Count);
        }

        [Fact]
        public void A_stale_click_after_the_text_was_cleared_changes_nothing()
        {
            // Bug found by this suite: JumpTo marked the text "held" and dropped the pause before the document threw.
            var (c, doc, e) = Make(Sentences(3));
            c.Clear();
            c.JumpTo(2, 0);
            Assert.False(c.ClearHeld);
            Assert.False(c.IsSpeaking);
            Assert.Empty(e.Calls);
        }

        [Theory]
        [InlineData(2, 0)]
        [InlineData(0, 999)]
        [InlineData(-1, 1)]
        [InlineData(999, 1000)]
        public void Play_range_with_odd_bounds_never_throws(int first, int last)
        {
            var (c, _, e) = Make(Sentences(3));
            Assert.Null(Record.Exception(() => c.PlayRange(first, last)));
            Assert.True(Live(e) <= 1);
        }

        [Fact]
        public void Commands_on_an_empty_document_are_harmless()
        {
            var doc = new ReadingDocument();
            var e = new FakeEngine();
            var c = new ReadingController(doc, _ => e, delay: (_, _) => Task.CompletedTask);
            Assert.Null(Record.Exception(() =>
            {
                c.Play(); c.Pause(); c.TogglePlayPause(); c.Skip(); c.Rewind(); c.JumpTo(0, 0); c.PlayRange(0, 0);
                c.ContinueFromPause(); c.Interrupt(); c.Clear();
            }));
            Assert.Empty(e.Calls);
            Assert.False(c.IsSpeaking);
        }

        [Fact]
        public void When_both_the_neural_voice_and_the_fallback_fail_reading_stops_and_says_so_once()
        {
            var neural = new VoiceInfo("n", "Neural", "N", true);
            var plain = new VoiceInfo("p", "Plain", "P", false);
            var doc = new ReadingDocument();
            var ne = new FakeEngine { FailNext = new InvalidOperationException("model broke") };
            var pe = new FakeEngine { FailNext = new InvalidOperationException("sapi broke") };
            var c = new ReadingController(doc, v => v?.IsNeural == true ? ne : pe, () => plain, delay: (_, _) => Task.CompletedTask)
            {
                Voice = neural,
            };
            var notices = new List<string>();
            c.Notice += notices.Add;
            doc.Append(Sentences(3));
            c.Play();
            Assert.False(c.IsPlaying);
            Assert.Equal(2, notices.Count);   // the fallback, then the failure: not a loop
            Assert.Equal(plain, c.Voice);
        }
    }
}
