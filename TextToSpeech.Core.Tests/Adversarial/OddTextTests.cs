using System.Diagnostics;
using TextToSpeech.Core.Reading;

// Edge and adversarial text (implementation tier): empty, whitespace, huge, no punctuation, odd Unicode, hostile markdown.
// The promise: nothing throws, nothing is lost, and large input stays fast enough for the UI thread.
namespace TextToSpeech.Core.Tests.Adversarial
{
    public class OddTextTests
    {
        private static string Words(string s) => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\r\n\t\r\n")]
        [InlineData("​​")]
        public void Empty_or_blank_text_adds_nothing(string? text)
        {
            var doc = new ReadingDocument();
            Assert.Equal(0, doc.Append(text));
            Assert.Equal(0, doc.AppendMarkdown(text));
            Assert.True(doc.IsAtEnd);
        }

        [Theory]
        [InlineData("Hello 👋🏽 world. Family: 👨‍👩‍👧‍👦 is one emoji.")]
        [InlineData("مرحبا بالعالم. שלום עולם.")]
        [InlineData("日本語の文です。二つ目の文です。")]
        [InlineData("Ünïcödé çàn bé réàd. Ça va?")]
        [InlineData("Tab\there and a non-breaking space.")]
        public void Any_script_or_emoji_is_kept_word_for_word(string text)
        {
            var doc = new ReadingDocument();
            Assert.True(doc.Append(text) > 0);
            string joined = string.Join(" ", doc.Sentences.Select(s => s.Text));
            Assert.Equal(Words(text.Replace(' ', ' ')), Words(joined.Replace(' ', ' ')));
        }

        [Fact]
        public void A_long_run_with_no_punctuation_is_still_read_in_full()
        {
            string text = string.Join(" ", Enumerable.Range(0, 5_000).Select(i => "word" + i));
            var doc = new ReadingDocument();
            Assert.True(doc.Append(text) > 0);
            Assert.Equal(text, Words(string.Join(" ", doc.Sentences.Select(s => s.Text))));
        }

        [Fact]
        public void A_megabyte_of_text_loads_and_jumps_quickly()
        {
            string text = string.Join(" ", Enumerable.Range(0, 25_000).Select(i => $"This is sentence {i} of a long document."));
            Assert.True(text.Length > 1_000_000);
            var doc = new ReadingDocument();
            var e = new FakeEngine();
            var c = new ReadingController(doc, _ => e, delay: (_, _) => Task.CompletedTask);

            var sw = Stopwatch.StartNew();
            doc.Append(text);
            long load = sw.ElapsedMilliseconds;
            Assert.Equal(25_000, doc.Count);
            Assert.True(load < 5_000, $"load took {load} ms");

            // A word click deep in the document must not freeze the window (goal bound: 500 ms).
            sw.Restart();
            c.JumpTo(20_000, 3);
            Assert.True(sw.ElapsedMilliseconds < 500, $"jump took {sw.ElapsedMilliseconds} ms");
            Assert.Equal("This is sentence 20000 of a long document.", doc.Sentences[20_000].Text);
            Assert.EndsWith(e.Calls[^1].Text.Trim(), doc.Sentences[20_000].Text);

            sw.Restart();
            for (int i = 0; i < 50; i++) c.JumpTo((i * 997) % doc.Count, 0);
            Assert.True(sw.ElapsedMilliseconds < 2_000, $"50 jumps took {sw.ElapsedMilliseconds} ms");
        }

        [Fact]
        public void Each_sentence_finish_on_a_big_document_stays_cheap()
        {
            var doc = new ReadingDocument();
            var e = new FakeEngine();
            var c = new ReadingController(doc, _ => e, delay: (_, _) => Task.CompletedTask);
            doc.Append(string.Join(" ", Enumerable.Range(0, 10_000).Select(i => $"Line {i} here.")));
            c.Play();
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 200; i++) e.Calls[^1].Done.TrySetResult();
            Assert.Equal(200, doc.Position.Sentence);
            Assert.True(sw.ElapsedMilliseconds < 1_000, $"200 sentence steps took {sw.ElapsedMilliseconds} ms");
        }

        [Theory]
        [InlineData("#######")]
        [InlineData("- \n- \n- ")]
        [InlineData("```")]
        [InlineData("```\nunclosed code fence with text")]
        [InlineData("**********")]
        [InlineData("[]()")]
        [InlineData("> > > > > > > > deep quote")]
        [InlineData("|a|b|\n|-|-|\n|1|2|")]
        [InlineData("1.\n2.\n3.")]
        [InlineData("<!-- tts-pause -->")]
        public void Hostile_markdown_never_throws(string text)
        {
            var doc = new ReadingDocument();
            Assert.Null(Record.Exception(() => doc.AppendMarkdown(text, true, new[] { new PauseSpec("p", null, text.Length) })));
            Assert.Null(Record.Exception(() => doc.AppendMarkdown(text, false)));
        }

        [Fact]
        public void Deeply_nested_lists_do_not_blow_the_stack()
        {
            string text = string.Join("\n", Enumerable.Range(0, 500).Select(i => new string(' ', i * 2) + "- level " + i));
            var doc = new ReadingDocument();
            Assert.Null(Record.Exception(() => doc.AppendMarkdown(text)));
            Assert.True(doc.Count > 0);
        }

        [Theory]
        [InlineData(-10)]
        [InlineData(int.MaxValue)]
        public void A_pause_offset_outside_the_text_does_not_throw(int at)
        {
            var doc = new ReadingDocument();
            Assert.Null(Record.Exception(() => doc.AppendMarkdown("One. Two.", true, new[] { new PauseSpec("p", null, at) })));
        }
    }
}
