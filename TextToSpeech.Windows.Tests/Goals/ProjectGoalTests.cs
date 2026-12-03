using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TextToSpeech.Shell;
using Xunit;

// GOAL tests for the project's lasting promises that live in the Windows app (docs/goals/project.md, ids PRJ-n).
// Do not change or weaken one without discussing the goal first (docs/goals/README.md).
namespace TextToSpeech.Windows.Tests.Goals;

public class ProjectGoalTests
{
    // ---- PRJ-5: times shown to people are 12-hour with AM or PM ----

    [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-5")]
    public void Inbox_times_are_12_hour_with_am_or_pm_at_every_hour()
    {
        var now = new DateTimeOffset(2026, 6, 15, 23, 59, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 6, 15)));
        for (int hour = 0; hour < 24; hour++)
        {
            var today = new DateTimeOffset(2026, 6, 15, hour, 5, 0, now.Offset);
            var earlier = today.AddDays(-3);
            foreach (var shown in new[] { InboxView.When(today, now), InboxView.When(earlier, now) })
            {
                Assert.Matches(@"(^|\s)(1[0-2]|[1-9]):[0-5]\d (AM|PM)$", shown);
            }
        }
    }

    [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-5")]
    public void The_time_picker_offers_12_hour_times_with_am_and_pm()
    {
        Sta.Run(() =>
        {
            var picker = new TimeOfDayPicker("Quiet from");
            var boxes = picker.Children.OfType<System.Windows.Controls.ComboBox>().ToList();
            var all = boxes.SelectMany(b => b.Items.Cast<object>().Select(i => i.ToString()!)).ToList();
            Assert.Contains("AM", all);
            Assert.Contains("PM", all);
            var hours = boxes.First().Items.Cast<object>().Select(i => int.Parse(i.ToString()!)).ToList();
            Assert.Equal(Enumerable.Range(1, 12), hours.OrderBy(h => h));
        });
    }

    // ---- PRJ-21: every control has a name a screen reader can say ----

    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly string[] Controls = { "Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "Slider", "ComboBox", "TextBox", "PasswordBox", "ListBox" };

    public static IEnumerable<object[]> Windows() =>
        Directory.GetFiles(Path.Combine(RepoRoot(), "TextToSpeech"), "*.xaml")
            .Where(f => !f.EndsWith("App.xaml") && !f.EndsWith("Styles.xaml"))
            .Select(f => new object[] { Path.GetFileName(f) });

    [Theory, Trait("Tier", "Goal"), Trait("Goal", "PRJ-21")]
    [MemberData(nameof(Windows))]
    public void Every_control_in_the_window_has_a_screen_reader_name(string file)
    {
        string path = Path.Combine(RepoRoot(), "TextToSpeech", file);
        var doc = XDocument.Load(path, LoadOptions.SetLineInfo);
        string codeBehind = File.Exists(path + ".cs") ? File.ReadAllText(path + ".cs") : "";
        var unnamed = doc.Descendants()
            .Where(e => e.Name.Namespace == Wpf && Controls.Contains(e.Name.LocalName))
            .Where(e => !e.Ancestors().Any(a => a.Name.LocalName is "Style" or "ControlTemplate" or "Setter"))
            .Where(e => !HasAccessibleName(e) && !NamedInCode(e, codeBehind))
            .Select(e => $"{e.Name.LocalName} {(string?)e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) ?? ""} line {((System.Xml.IXmlLineInfo)e).LineNumber}")
            .ToList();
        Assert.True(unnamed.Count == 0, file + ": no screen reader name on " + string.Join(", ", unnamed));
    }

    private static bool HasAccessibleName(XElement e)
    {
        if (e.Attributes().Any(a => a.Name.LocalName is "AutomationProperties.Name" or "AutomationProperties.LabeledBy"))
        {
            return true;
        }
        if (e.Elements().Any(c => c.Name.LocalName is "AutomationProperties.Name" or "AutomationProperties.LabeledBy"))
        {
            return true;
        }
        if (e.Name.LocalName is "Button" or "ToggleButton" or "RepeatButton" or "CheckBox" or "RadioButton")
        {
            // Text content is read out; an icon glyph (private use area) is not.
            if (Readable((string?)e.Attribute("Content")))
            {
                return true;
            }
            if (e.Descendants().Any(d => Readable((string?)d.Attribute("Text")) || Readable((string?)d.Attribute("Content")))
                || e.Nodes().OfType<XText>().Any(t => Readable(t.Value)))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The window's code gives the control its name (AutomationProperties.SetName(control, ...)).</summary>
    private static bool NamedInCode(XElement e, string codeBehind)
    {
        string? name = (string?)e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"));
        return name != null && Regex.IsMatch(codeBehind, @"SetName\(\s*" + Regex.Escape(name) + @"\s*,");
    }

    private static bool Readable(string? text) =>
        text != null && (text.StartsWith("{Binding") || Regex.IsMatch(text, @"\p{L}") && !Regex.IsMatch(text, @"^[-\s]*$"));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "TextToSpeech.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found");
    }
}
