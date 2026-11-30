using System.Diagnostics;
using Xunit;

namespace TextToSpeech.Tests;

/// <summary>
/// Adversarial input for every built-in filter and both pipelines (implementation tier): filters run on whatever the user
/// copies, so they must never throw, never hang on pathological text, and never turn real text into nothing.
/// </summary>
public class FilterAdversarialTests
{
    public static IEnumerable<object[]> Nasty() => new[]
    {
        new object[] { "" },
        new object[] { " " },
        new object[] { "\r\n\r\n\r\n" },
        new object[] { "[" },
        new object[] { "]" },
        new object[] { "[[[[[[[[[[" },
        new object[] { "(" + new string('a', 10_000) },
        new object[] { string.Concat(Enumerable.Repeat("(Smith, ", 5_000)) },
        new object[] { string.Concat(Enumerable.Repeat("[1", 5_000)) },
        new object[] { string.Concat(Enumerable.Repeat("p. ", 5_000)) },
        new object[] { string.Concat(Enumerable.Repeat("*", 20_000)) },
        new object[] { string.Concat(Enumerable.Repeat("_", 20_000)) },
        new object[] { string.Concat(Enumerable.Repeat("a ", 50_000)) },
        new object[] { "Emoji 👨‍👩‍👧 and RTL مرحبا (Smith, 2004) [1]." },
        new object[] { "\u0000\u0001\u0002 control characters" },
        new object[] { "\ud800 lone surrogate" },
        new object[] { string.Join("\n", Enumerable.Range(0, 5_000).Select(i => "line " + i)) },
    };

    [Theory]
    [MemberData(nameof(Nasty))]
    public void Every_filter_survives_pathological_text_quickly(string input)
    {
        foreach (var filter in FilterRegistry.All)
        {
            string text = input;
            var sw = Stopwatch.StartNew();
            var ex = Record.Exception(() => filter.Apply(ref text));
            sw.Stop();
            Assert.True(ex == null || ex is System.Text.RegularExpressions.RegexMatchTimeoutException,
                $"{filter.Id} threw {ex?.GetType().Name}");
            Assert.NotNull(text);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"{filter.Id} took {sw.ElapsedMilliseconds} ms");
        }
    }

    [Theory]
    [MemberData(nameof(Nasty))]
    public void Both_pipelines_survive_pathological_text(string input)
    {
        var settings = new FilterSettings();
        string a = input, b = input;
        Assert.Null(Record.Exception(() => Filters.ApplyClipboardFilters(ref a, settings)));
        Assert.Null(Record.Exception(() => Filters.ApplyOcrFilters(ref b, settings)));
    }

    [Theory]
    [InlineData("The quick brown fox jumps over the lazy dog.")]
    [InlineData("Plain prose with numbers 1, 2 and 3, and a date: March 4, 2025.")]
    [InlineData("Code: var x = list[0]; if (a) { b(); }")]
    [InlineData("A question? An answer! An aside (like this one).")]
    public void Ordinary_text_comes_through_every_filter_with_its_words(string input)
    {
        var settings = new FilterSettings();
        string text = input;
        Filters.ApplyClipboardFilters(ref text, settings);
        foreach (var word in new[] { "quick", "prose", "var", "question" }.Where(w => input.Contains(w)))
        {
            Assert.Contains(word, text);
        }
        Assert.False(string.IsNullOrWhiteSpace(text));
    }

    [Fact]
    public void Running_the_clipboard_filters_twice_changes_nothing_more()
    {
        string once = "History[edit]\nThe sky is blue.[1] People agree (Smith, 2004). See p. 12 for more.";
        var settings = new FilterSettings();
        Filters.ApplyClipboardFilters(ref once, settings);
        string twice = once;
        Filters.ApplyClipboardFilters(ref twice, settings);
        Assert.Equal(once, twice);
    }

    [Fact]
    public void A_filter_switched_off_is_not_run()
    {
        var settings = new FilterSettings();
        foreach (var f in FilterRegistry.All) settings.SetEnabled(f.Id, false);
        string text = "The sky is blue.[1] (Smith, 2004)";
        Filters.ApplyClipboardFilters(ref text, settings);
        Assert.Contains("[1]", text);
        Assert.Contains("Smith", text);
    }

    [Fact]
    public void Filter_ids_are_unique_and_stable_strings()
    {
        var ids = FilterRegistry.All.Select(f => f.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.Matches("^[a-z0-9-]+$", id));
        // Saved settings hold these ids: renaming one silently turns a filter the user switched off back on.
        Assert.Contains("wikipedia", ids);
        Assert.Contains("author-year", ids);
        Assert.Contains("page-citations", ids);
        Assert.Contains("ahit", ids);
    }
}
