using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

// GOAL tests for PRJ-2 (keyboard reach) and PRJ-10 (every control has a name a screen reader can say).
// They read the app's XAML as plain XML, so they need no WPF and survive layout redesigns.
// Known debt is a RATCHET: the allowed counts below may only go down. Raising one is a goal change: discuss it first.
namespace TextToSpeech.Core.Tests.Goals
{
    public class XamlAccessibilityGoalTests
    {
        private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

        private static string AppFolder([CallerFilePath] string here = "") =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "TextToSpeech"));

        private static IEnumerable<(string File, XElement El)> Controls(params string[] tags)
        {
            foreach (var path in Directory.GetFiles(AppFolder(), "*.xaml"))
            {
                var file = Path.GetFileName(path);
                if (file is "App.xaml" or "Styles.xaml") continue;
                foreach (var el in XDocument.Load(path).Descendants().Where(e => tags.Contains(e.Name.LocalName)))
                    yield return (file, el);
            }
        }

        private static bool HasName(XElement el)
        {
            bool Attr(string suffix) => el.Attributes().Any(a => a.Name.LocalName.EndsWith(suffix));
            if (Attr("AutomationProperties.Name") || Attr("AutomationProperties.LabeledBy")) return true;
            string tag = el.Name.LocalName;
            string? content = (string?)el.Attribute("Content");
            if ((tag is "CheckBox" or "RadioButton" or "Button") && content != null && Regex.IsMatch(content, "[A-Za-z]{3}")) return true;
            // a visible text label inside the control
            return el.Descendants().Any(c => c.Name.LocalName == "TextBlock" && Regex.IsMatch((string?)c.Attribute("Text") ?? "", "[A-Za-z]{3}"));
        }

        // Known debt (counts of controls without a name, per window). Only ever lower these.
        private static readonly Dictionary<string, int> UnnamedAllowed = new()
        {
            ["FilterEditorWindow.xaml"] = 8,
            ["MainWindow.xaml"] = 5,
            ["ReadingPopupWindow.xaml"] = 1,
        };

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-10")]
        public void Controls_without_an_accessible_name_never_increase()
        {
            var unnamed = Controls("Button", "ToggleButton", "Slider", "CheckBox", "RadioButton", "ComboBox", "TextBox")
                .Where(c => !HasName(c.El))
                .GroupBy(c => c.File)
                .ToDictionary(g => g.Key, g => g.Count());

            foreach (var (file, count) in unnamed)
            {
                int allowed = UnnamedAllowed.GetValueOrDefault(file, 0);
                Assert.True(count <= allowed, $"{file}: {count} controls without an accessible name (allowed {allowed}). Give the new control an AutomationProperties.Name.");
            }
        }

        [Fact, Trait("Tier", "Goal"), Trait("Goal", "PRJ-2")]
        public void The_main_window_transport_buttons_stay_reachable_by_keyboard()
        {
            // Stop, Skip, Back, Play/Pause and Clear must be able to take focus (Tab).
            var blocked = Controls("Button")
                .Where(c => c.File == "MainWindow.xaml")
                .Where(c => ((string?)c.El.Attribute(X + "Name") ?? "").StartsWith("___"))
                .Where(c => (string?)c.El.Attribute("Focusable") == "False" || (string?)c.El.Attribute("IsTabStop") == "False")
                .Select(c => (string?)c.El.Attribute(X + "Name"))
                .ToList();
            Assert.Empty(blocked);
            Assert.True(Controls("Button").Count(c => c.File == "MainWindow.xaml" && ((string?)c.El.Attribute(X + "Name") ?? "").StartsWith("___")) >= 5,
                "expected the five transport buttons (Back, Play or pause, Next, Stop, Clear)");
        }
    }
}
