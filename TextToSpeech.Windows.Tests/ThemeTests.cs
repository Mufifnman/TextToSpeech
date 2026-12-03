using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using TextToSpeech;
using Xunit;

namespace TextToSpeech.Windows.Tests;

public class ThemeTests
{
    // WPF allows one Application per process and ties it to one thread, so every test runs on the
    // same background STA thread with its own dispatcher.
    private static readonly Lazy<System.Windows.Threading.Dispatcher> Ui = new(() =>
    {
        System.Windows.Threading.Dispatcher? dispatcher = null;
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    });

    internal static void RunSta(Action action)
    {
        Exception? failure = null;
        Ui.Value.Invoke(() =>
        {
            try { action(); } catch (Exception ex) { failure = ex; }
        });
        if (failure != null) throw new Exception("UI test failed: " + failure, failure);
    }

    internal static Application LoadStyles()
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (app.Resources.MergedDictionaries.Count == 0)
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/TextToSpeech;component/Styles.xaml")
            });
        }
        ThemeManager.Apply();
        return app;
    }

    [Fact]
    public void StylesFileParses_AndThemedControlsBuildTheirTemplates()
    {
        RunSta(() =>
        {
            LoadStyles();

            var button = new Button { Content = "x" };
            var textBox = new TextBox { Text = "x" };
            var item = new MenuItem { Header = "item", IsCheckable = true, IsChecked = true };
            item.Items.Add(new MenuItem { Header = "sub" });   // submenu header with a popup
            var vertical = new ScrollBar { Orientation = Orientation.Vertical };
            var horizontal = new ScrollBar { Orientation = Orientation.Horizontal };
            var sliderH = new Slider { Orientation = Orientation.Horizontal, Minimum = 0, Maximum = 10 };
            var sliderV = new Slider { Orientation = Orientation.Vertical, Minimum = 0, Maximum = 10, Height = 100 };
            var tip = new ToolTip { Content = "tip" };
            var viewer = new ScrollViewer { Content = new TextBlock { Text = "x" } };
            var section = new Expander { Header = "Section", Content = new TextBlock { Text = "inside" }, IsExpanded = true };
            var menu = new ContextMenu();
            menu.Items.Add(item);
            menu.Items.Add(new Separator());

            foreach (FrameworkElement element in new FrameworkElement[] { button, textBox, item, menu, vertical, horizontal, sliderH, sliderV, tip, viewer, section })
            {
                element.ApplyTemplate();
                element.Measure(new Size(300, 100));
            }
            Assert.True(button.DesiredSize.Width > 0);
        });
    }

    [Fact]
    public void ThemeDefinesEveryBrushTheWindowsUse()
    {
        RunSta(() =>
        {
            var app = LoadStyles();
            string[] keys =
            {
                "ThemeBackground", "ThemeSurface", "ThemeText", "ThemeSubtle", "ThemeBorder", "ThemeAccent",
                "ThemeButton", "ThemeButtonHover", "ThemeButtonPressed", "ThemeFlatHover", "ThemeFlatPressed", "ThemeOverlay",
                "ReadSentenceBrush", "ReadWordBrush", "ReadHoverBrush", "ReadReadBrush",
            };
            foreach (string key in keys)
            {
                Assert.True(app.Resources[key] is Brush, "missing theme brush " + key);
            }
        });
    }

    // Building the main window and dialogs catches XAML that compiles but fails at runtime (missing
    // resources, bad templates). It also checks the main window allows transparency: Windows refuses to
    // make a normal WPF window see-through after it exists, so the window draws its own title bar, and
    // that is what lets the opacity setting work.
    [Fact]
    public void MainWindowAndDialogsBuildWithTheThemedStyles()
    {
        RunSta(() =>
        {
            LoadStyles();

            var main = new MainWindow();
            Assert.True(main.AllowsTransparency);
            Assert.Equal(WindowStyle.None, main.WindowStyle);
            main.Opacity = 0.5;
            Assert.Equal(0.5, main.Opacity);
            main.ApplyTemplate();
            main.Measure(new Size(780, 400));
            main.Arrange(new Rect(0, 0, 780, 400));
            main.UpdateLayout();

            var settings = new SettingsWindow(new AppSettings(), () => { });
            settings.ApplyTemplate();
            settings.Measure(new Size(400, 300));
        });
    }
}

public class SettingsSliderTests
{
    // Each slider in the settings dialog is applied right away and saved, and touches only its own setting.
    [Theory]
    [InlineData("opacitySlider", 55, nameof(TextToSpeech.AppSettings.WindowOpacity), 0.55)]
    [InlineData("popupOpacitySlider", 60, nameof(TextToSpeech.AppSettings.PopupOpacity), 0.6)]       // separate from the window's opacity
    [InlineData("gapSlider", 650, nameof(TextToSpeech.AppSettings.SentenceGapMs), 650)]
    public void MovingASlider_AppliesTheValueLive_SavesIt_AndLeavesTheOtherSettings(string slider, double value, string setting, double expected)
    {
        string file = Path.Combine(Path.GetTempPath(), "tts-test-settings-" + Guid.NewGuid() + ".json");
        try
        {
            Sta.Run(() =>
            {
                var settings = new TextToSpeech.AppSettings { PathOverride = file };
                int applied = 0;
                var dialog = new TextToSpeech.SettingsWindow(settings, () => applied++);

                ((System.Windows.Controls.Slider)dialog.FindName(slider)).Value = value;

                double read(TextToSpeech.AppSettings s) => Convert.ToDouble(typeof(TextToSpeech.AppSettings).GetProperty(setting)!.GetValue(s));
                Assert.Equal(expected, read(settings), 3);
                Assert.True(applied >= 1);                       // the window is told right away
                var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)).RootElement;
                Assert.Equal(expected, saved.GetProperty(setting).GetDouble(), 3);   // and it is saved
                if (setting != nameof(TextToSpeech.AppSettings.WindowOpacity))
                    Assert.Equal(1.0, settings.WindowOpacity, 3);   // the window's own opacity is untouched
            });
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }
}

internal static class Sta
{
    // Windows built by the tests need the app's styles (IconFont and others), which live in the one Application of the
    // process, so these run on the same UI thread as ThemeTests with the styles loaded.
    public static void Run(Action action) => ThemeTests.RunSta(() =>
    {
        ThemeTests.LoadStyles();
        action();
    });
}

public class SettingsSectionTests
{
    [Fact]
    public void SectionsRememberTheirOpenState_AndOpenAgainTheNextTime()
    {
        string file = Path.Combine(Path.GetTempPath(), "tts-test-settings-" + Guid.NewGuid() + ".json");
        try
        {
            Sta.Run(() =>
            {
                var settings = new TextToSpeech.AppSettings { PathOverride = file };
                var first = new TextToSpeech.SettingsWindow(settings, () => { });
                var hotkeys = (System.Windows.Controls.Expander)first.FindName("hotkeyExpander");
                var opacity = (System.Windows.Controls.Expander)first.FindName("opacityExpander");
                Assert.False(hotkeys.IsExpanded);   // sections start collapsed
                Assert.False(opacity.IsExpanded);

                hotkeys.IsExpanded = true;
                Assert.Contains("hotkeys", settings.ExpandedSections);
                Assert.DoesNotContain("opacity", settings.ExpandedSections);

                var second = new TextToSpeech.SettingsWindow(settings, () => { });
                Assert.True(((System.Windows.Controls.Expander)second.FindName("hotkeyExpander")).IsExpanded);
                Assert.False(((System.Windows.Controls.Expander)second.FindName("opacityExpander")).IsExpanded);

                hotkeys.IsExpanded = false;
                Assert.DoesNotContain("hotkeys", settings.ExpandedSections);
            });
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }
}

public class OcrSettingTests
{
    [Theory]
    [InlineData("Tesseract", TextToSpeech.OcrOptions.Tesseract)]
    [InlineData("tesseract", TextToSpeech.OcrOptions.Tesseract)]
    [InlineData("garbage", TextToSpeech.OcrOptions.Windows)]
    [InlineData("99", TextToSpeech.OcrOptions.Windows)]
    public void SavedOcrEngine_MapsToTheOption_AndBadValuesFallBackToWindows(string saved, TextToSpeech.OcrOptions expected)
    {
        Assert.Equal(expected, new TextToSpeech.AppSettings { OcrEngine = saved }.GetOcrOption());
    }

    [Fact]
    public void ChoosingTesseractInSettings_IsAppliedAndSaved()
    {
        string file = Path.Combine(Path.GetTempPath(), "tts-test-settings-" + Guid.NewGuid() + ".json");
        try
        {
            Sta.Run(() =>
            {
                var settings = new TextToSpeech.AppSettings { PathOverride = file };
                int applied = 0;
                var dialog = new TextToSpeech.SettingsWindow(settings, () => applied++);
                var button = (System.Windows.Controls.Button)dialog.FindName("ocrButton");
                Assert.Equal("Windows", ((System.Windows.Controls.TextBlock)dialog.FindName("ocrButtonText")).Text);
                var tesseract = button.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>().Single(i => (string)i.Header == "Tesseract");
                tesseract.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                Assert.Equal("Tesseract", ((System.Windows.Controls.TextBlock)dialog.FindName("ocrButtonText")).Text);

                Assert.Equal(TextToSpeech.OcrOptions.Tesseract, settings.GetOcrOption());
                Assert.True(applied >= 1);
                Assert.Contains("Tesseract", File.ReadAllText(file));
            });
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }
}

public class SentenceGapTests
{
    [Fact]
    public void DefaultGapIsAbout300ms_AndIsAnAppSetting()
    {
        Assert.Equal(300, new TextToSpeech.AppSettings().SentenceGapMs);
    }

    [Theory]
    [InlineData(false, 0, 0)]            // 0 turns the pause off
    [InlineData(false, 5000, 2000)]      // capped
    [InlineData(false, -10, 0)]
    [InlineData(true, 800, 0)]           // nothing is added after the last sentence
    public void GapAfter(bool last, int configured, int expectedMs)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), TextToSpeech.SentencePacing.GapAfter(last, configured));
    }
}

public class RaiseTrackerTests
{
    private sealed class Clock
    {
        public DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        public void Advance(double seconds) => Now = Now.AddSeconds(seconds);
    }

    private static (TextToSpeech.RaiseTracker tracker, Clock clock) Make()
    {
        var clock = new Clock();
        return (new TextToSpeech.RaiseTracker(() => clock.Now), clock);
    }

    [Fact]
    public void RaisedByApp_ThenReadFinishes_Minimizes()
    {
        var (t, clock) = Make();
        t.AppRaised();
        t.Activated();              // the app's own raise activates the window: ignored
        clock.Advance(20);
        Assert.True(t.TakeMinimize());
        Assert.False(t.TakeMinimize()); // only once
    }

    [Fact]
    public void LosingFocusAndGettingItBackByHand_CancelsTheMinimize()
    {
        var (t, clock) = Make();
        t.AppRaised();
        t.Activated();
        clock.Advance(5);           // user clicks elsewhere, then comes back later
        t.Activated();
        Assert.False(t.TakeMinimize());
    }

    [Fact]
    public void ClickingOrTypingInTheWindow_CancelsTheMinimize()
    {
        var (t, _) = Make();
        t.AppRaised();
        t.UserInteracted();
        Assert.False(t.TakeMinimize());
    }

    [Fact]
    public void NeverRaisedByTheApp_NeverMinimizes()
    {
        var (t, clock) = Make();
        t.Activated();
        clock.Advance(30);
        Assert.False(t.TakeMinimize());
    }

    [Fact]
    public void ActivationRightAfterTheRaise_IsNotAManualFocus()
    {
        var (t, clock) = Make();
        t.AppRaised();
        clock.Advance(0.5);         // inside the grace period
        t.Activated();
        Assert.True(t.RaisedByApp);
    }
}
