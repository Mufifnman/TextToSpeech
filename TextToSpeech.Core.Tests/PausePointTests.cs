using TextToSpeech.Core.Reading;
using TextToSpeech.Speech;

namespace TextToSpeech.Core.Tests
{
    public class PausePointTests
    {
        private sealed class Rig
        {
            public ReadingDocument Document { get; } = new();
            public FakeEngine Engine { get; } = new();
            public List<TimeSpan> Gaps { get; } = new();
            public int Finished, PauseReached;
            public ReadingController Controller { get; }

            public Rig(string text, params PauseSpec[] pauses)
            {
                Controller = new ReadingController(Document, _ => Engine, delay: (gap, _) => { Gaps.Add(gap); return Task.CompletedTask; })
                {
                    Voice = new VoiceInfo("plain:1", "Plain", "Fake", IsNeural: false),
                    GapMs = 300,
                };
                Controller.Finished += () => Finished++;
                Controller.PauseReached += () => PauseReached++;
                Document.AppendMarkdown(text, pauses: pauses);
            }
        }

        private const string Text = "Intro.\n\n1. Which branch?\n2. Add tests?";

        private static PauseSpec[] Both() => new[]
        {
            new PauseSpec("q1", "Which branch?", Text.IndexOf("Which", StringComparison.Ordinal)),
            new PauseSpec("q2", "Add tests?", Text.IndexOf("Add", StringComparison.Ordinal)),
        };

        [Fact]
        public void AQuestionOnTheLastSentence_HoldsFinished_UntilResumed()
        {
            var rig = new Rig("Only question?", new PauseSpec("q1", "Only question?", 0));
            rig.Controller.Play();
            rig.Engine.Finish(0);

            Assert.Equal(0, rig.Finished);
            Assert.Equal(1, rig.PauseReached);
            Assert.Equal("q1", rig.Controller.PausedAt!.Point.Id);
            Assert.False(rig.Controller.IsPlaying);
            Assert.True(rig.Document.IsAtEnd);

            rig.Controller.TogglePlayPause();
            Assert.Equal(1, rig.Finished);
            Assert.Null(rig.Controller.PausedAt);
            Assert.True(rig.Document.Sentences[0].Pause!.Answered);   // resuming by hand answers the pause
        }

        [Fact]
        public void Rewind_AtAQuestion_ClearsTheWaitingState_ButNotTheQuestion()
        {
            var rig = new Rig(Text, Both());
            rig.Controller.Play();
            rig.Engine.Finish(0);
            rig.Engine.Finish(1);
            rig.Controller.Rewind();

            Assert.Null(rig.Controller.PausedAt);
            Assert.False(rig.Document.Sentences[1].Pause!.Answered);
            Assert.Equal(1, rig.Document.Position.Sentence);
        }

        [Fact]
        public void PlayRange_PlaysJustThoseSentences_ThenStops()
        {
            var rig = new Rig("- One.\n- Two. Two b.\n- Three.");
            rig.Controller.PlayRange(1, 2);

            Assert.Equal("Two.", rig.Engine.Calls[0].Text);
            rig.Engine.Finish(0);
            Assert.Equal("Two b.", rig.Engine.Calls[1].Text);
            rig.Engine.Finish(1);

            Assert.Equal(2, rig.Engine.Calls.Count);            // "Three." was not started
            Assert.False(rig.Controller.IsPlaying);
            Assert.Equal(3, rig.Document.Position.Sentence);    // Play would continue after the line
            Assert.Equal(0, rig.Finished);

            rig.Controller.Play();                              // normal play carries on after the line
            Assert.Equal("Three.", rig.Engine.Calls[2].Text);
        }

        [Fact]
        public void PlayRange_IsEndedBySkip_SoReadingCarriesOnNormally()
        {
            var rig = new Rig("One.\n\nTwo.\n\nThree.\n\nFour.");
            rig.Controller.PlayRange(0, 0);
            rig.Controller.Skip();                 // the user moved on by hand
            rig.Engine.Finish(1);                  // "Two." done: no longer a one-line request, so Three follows

            Assert.Equal("Three.", rig.Engine.Calls[2].Text);
            Assert.True(rig.Controller.IsPlaying);
        }

        [Fact]
        public void PlayRange_FromAQuestionWait_RestoresTheWaitAfterTheLine()
        {
            var rig = new Rig(Text, Both());
            rig.Controller.Play();
            rig.Engine.Finish(0);
            rig.Engine.Finish(1);
            var before = rig.Document.Position;
            Assert.NotNull(rig.Controller.PausedAt);

            rig.Controller.PlayRange(0, 0);
            rig.Engine.Finish(rig.Engine.Calls.Count - 1);

            Assert.NotNull(rig.Controller.PausedAt);
            Assert.Equal("q1", rig.Controller.PausedAt!.Point.Id);
            Assert.Equal(before, rig.Document.Position);
        }

        [Fact]
        public void PlayRange_FromAQuestionWait_ThenAnswered_CarriesOnAfterTheLine()
        {
            var rig = new Rig(Text, Both());
            rig.Controller.Play();
            rig.Engine.Finish(0);
            rig.Engine.Finish(1);
            var point = rig.Controller.PausedAt!.Point;

            rig.Controller.PlayRange(0, 0);
            rig.Controller.MarkAnswered(point);                       // the answer arrives while the line plays
            rig.Engine.Finish(rig.Engine.Calls.Count - 1);

            Assert.Null(rig.Controller.PausedAt);
            Assert.True(rig.Controller.IsPlaying);
            Assert.Contains("Add tests?", rig.Engine.Calls[^1].Text);
        }

        [Fact]
        public void ClickingAWord_HoldsTheAutoClear_UntilNewTextOrClear()
        {
            var rig = new Rig("One. Two. Three.");
            Assert.False(rig.Controller.ClearHeld);

            rig.Controller.JumpTo(1, 0);
            Assert.True(rig.Controller.ClearHeld);

            rig.Document.AppendMarkdown("More text.");
            Assert.False(rig.Controller.ClearHeld);

            rig.Controller.PlayRange(0, 0);
            Assert.True(rig.Controller.ClearHeld);
            rig.Controller.Clear();
            Assert.False(rig.Controller.ClearHeld);
        }

        [Fact]
        public void ClearOnNewText_ReplacesFinishedText_ButNotWhileItPlaysOrWhenOff()
        {
            var rig = new Rig("One. Two.");
            rig.Controller.Play();
            rig.Engine.Finish(0);
            rig.Engine.Finish(1);
            Assert.True(rig.Document.IsAtEnd);
            Assert.False(rig.Controller.IsPlaying);

            rig.Document.Append("Stays.");                      // off (default): finished text is kept
            Assert.Equal(3, rig.Document.Count);

            rig.Controller.ClearOnNewText = true;
            rig.Controller.Play();                              // reads "Stays."
            Assert.True(rig.Controller.IsPlaying);
            rig.Document.Append("Added while playing.");        // still playing: never replaced
            Assert.Equal(4, rig.Document.Count);
            rig.Engine.Finish(2);
            rig.Engine.Finish(3);
            Assert.True(rig.Document.IsAtEnd);
            Assert.False(rig.Controller.IsPlaying);

            rig.Document.Append("Fresh.");                      // finished and on: the new request replaces it
            Assert.Equal(1, rig.Document.Count);
            Assert.Equal("Fresh.", rig.Document.Sentences[0].Text);
        }

        [Fact]
        public void PlayRange_WithAnIndexPastTheEnd_DoesNothing()
        {
            var rig = new Rig("Only.");
            rig.Controller.PlayRange(5, 6);

            Assert.Empty(rig.Engine.Calls);
        }
    }
}
