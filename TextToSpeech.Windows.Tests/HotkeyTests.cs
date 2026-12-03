using System.Text.Json;
using System.Windows.Input;
using TextToSpeech.Hotkeys;
using Xunit;

namespace TextToSpeech.Windows.Tests;

public class HotkeyBindingTests
{
    [Theory]
    [InlineData("Ctrl+Alt+R", ModifierKeys.Control | ModifierKeys.Alt, Key.R)]
    [InlineData("ctrl+shift+F5", ModifierKeys.Control | ModifierKeys.Shift, Key.F5)]
    [InlineData("Win+Alt+W", ModifierKeys.Windows | ModifierKeys.Alt, Key.W)]
    [InlineData("Alt+Space", ModifierKeys.Alt, Key.Space)]
    [InlineData("Alt+Delete", ModifierKeys.Alt, Key.Delete)]
    [InlineData(" Control + Alt + O ", ModifierKeys.Control | ModifierKeys.Alt, Key.O)]
    public void TryParse_ReadsModifiersAndKey(string text, ModifierKeys mods, Key key)
    {
        Assert.True(HotkeyBinding.TryParse(text, out var b));
        Assert.Equal(mods, b.Modifiers);
        Assert.Equal(key, b.Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("R")]               // no modifier
    [InlineData("Ctrl+Alt")]        // no key
    [InlineData("Ctrl+Alt+Banana")] // unknown key
    public void TryParse_RejectsInvalid(string? text)
    {
        Assert.False(HotkeyBinding.TryParse(text, out _));
    }

    [Fact]
    public void ToString_RoundTrips()
    {
        var b = new HotkeyBinding(ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt | ModifierKeys.Windows, Key.F12);
        Assert.Equal("Ctrl+Alt+Shift+Win+F12", b.ToString());
        Assert.True(HotkeyBinding.TryParse(b.ToString(), out var back));
        Assert.Equal(b, back);
    }
}

public class HotkeySettingsTests
{
    [Fact]
    public void Defaults_AreValidAndDistinct()
    {
        var s = new HotkeySettings();
        var all = new[] { s.GetReadSelection(), s.GetReadSelectionAndShow(), s.GetSummonWindow(), s.GetReadRegion(), s.GetReadRegionQuiet(), s.GetPlayPause(), s.GetClearAll() };
        Assert.All(all, b => Assert.True(b.IsValid));
        Assert.Equal(7, all.Distinct().Count());
        Assert.Equal(new HotkeyBinding(ModifierKeys.Control | ModifierKeys.Alt, Key.O), s.GetReadRegion());   // shows the window
        Assert.Equal(new HotkeyBinding(ModifierKeys.Alt, Key.O), s.GetReadRegionQuiet());                     // leaves it alone
        Assert.Equal(new HotkeyBinding(ModifierKeys.Alt, Key.Space), s.GetPlayPause());
        Assert.Equal(new HotkeyBinding(ModifierKeys.Alt, Key.Delete), s.GetClearAll());
    }

    [Fact]
    public void VoiceReplyDefaultsToCtrlAltSpace_DistinctFromPlayPause_AndTheOldCtrlAltVMovesOver()
    {
        var s = new HotkeySettings();
        Assert.Equal(new HotkeyBinding(ModifierKeys.Control | ModifierKeys.Alt, Key.Space), s.GetReplyByVoice());
        Assert.NotEqual(s.GetPlayPause(), s.GetReplyByVoice());   // Alt+Space plays or pauses; Ctrl+Alt+Space is a different key

        var old = new HotkeySettings { ReplyByVoice = "Ctrl+Alt+V" };   // what earlier builds saved
        old.FixOldDefaults();
        Assert.Equal("Ctrl+Alt+Space", old.ReplyByVoice);

        var chosen = new HotkeySettings { ReplyByVoice = "Ctrl+Shift+F9" };
        chosen.FixOldDefaults();
        Assert.Equal("Ctrl+Shift+F9", chosen.ReplyByVoice);
    }

    [Fact]
    public void OldSavedCtrlAltR_IsResetSoItDoesNotCollide()
    {
        var s = new HotkeySettings { ReadSelection = "Ctrl+Alt+R" };
        s.FixOldDefaults();
        Assert.Equal("Alt+R", s.ReadSelection);

        var custom = new HotkeySettings { ReadSelection = "Ctrl+Shift+Y" };
        custom.FixOldDefaults();
        Assert.Equal("Ctrl+Shift+Y", custom.ReadSelection);
    }

    [Fact]
    public void BadText_FallsBackToDefault()
    {
        var s = new HotkeySettings { ReadSelection = "garbage", ReadSelectionAndShow = "Alt", SummonWindow = "", ReadRegion = "Ctrl" };
        Assert.Equal(HotkeySettings.Default(nameof(HotkeySettings.ReadSelection)), s.GetReadSelection());
        Assert.Equal(HotkeySettings.Default(nameof(HotkeySettings.ReadSelectionAndShow)), s.GetReadSelectionAndShow());
        Assert.Equal(HotkeySettings.Default(nameof(HotkeySettings.SummonWindow)), s.GetSummonWindow());
        Assert.Equal(HotkeySettings.Default(nameof(HotkeySettings.ReadRegion)), s.GetReadRegion());
    }

    [Fact]
    public void Json_RoundTripsAndStaysHandEditable()
    {
        var s = new HotkeySettings { ReadSelection = "Ctrl+Shift+Y", ReadSelectionAndShow = "Ctrl+Shift+U" };
        string json = JsonSerializer.Serialize(s, HotkeySettings.WriteOptions);
        Assert.Contains("Ctrl+Shift+Y", json);
        var back = JsonSerializer.Deserialize<HotkeySettings>(json)!;
        Assert.Equal("Ctrl+Shift+Y", back.ReadSelection);
        Assert.Equal("Ctrl+Shift+U", back.ReadSelectionAndShow);
    }
}

public class ResponsiveLayoutTests
{
    [Theory]
    [InlineData(500, false)]
    [InlineData(699, false)]
    [InlineData(700, true)]
    [InlineData(780, true)]    // the default window is big: step buttons shown
    [InlineData(1400, true)]
    public void SpeedStepButtons_ShowOnlyWhenTheWindowIsBig(double width, bool shown)
    {
        Assert.Equal(shown, TextToSpeech.ResponsiveLayout.ShowSpeedStepButtons(width));
    }
}
