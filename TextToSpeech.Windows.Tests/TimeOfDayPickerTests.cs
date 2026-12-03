using TextToSpeech;
using Xunit;

namespace TextToSpeech.Windows.Tests;

public class TimeOfDayPickerTests
{
    [Theory]
    [InlineData(0, 0, "00:00")]
    [InlineData(7, 5, "07:05")]
    [InlineData(12, 0, "12:00")]
    [InlineData(13, 30, "13:30")]
    [InlineData(22, 0, "22:00")]
    public void TimeRoundTripsThroughTheDropDowns_AndIsStoredAs24HourText(int hour, int minute, string stored)
    {
        Sta.Run(() =>
        {
            var picker = new TimeOfDayPicker("test");
            picker.Time = new TimeSpan(hour, minute, 0);
            Assert.Equal(new TimeSpan(hour, minute, 0), picker.Time);
            Assert.Equal(stored, picker.Value);
        });
    }

    [Fact]
    public void AMinuteThatIsNotAMultipleOfFive_FromAnOlderVersion_IsKept()
    {
        Sta.Run(() =>
        {
            var picker = new TimeOfDayPicker("test");
            picker.Time = new TimeSpan(22, 7, 0);
            Assert.Equal("22:07", picker.Value);
        });
    }

    [Theory]
    [InlineData("22:00", true)]
    [InlineData("7:30", true)]
    [InlineData("10pm", false)]
    [InlineData("24:00", false)]
    public void StoredValuesParseTheSameWayAsTheReadPolicy(string text, bool ok)
    {
        Assert.Equal(ok, TimeOfDayPicker.TryParse(text, out _));
    }

    [Fact]
    public void ChangingASelectionRaisesChanged_ButSettingTheTimeInCodeDoesNot()
    {
        Sta.Run(() =>
        {
            var picker = new TimeOfDayPicker("test");
            int raised = 0;
            picker.Changed += () => raised++;
            picker.Time = new TimeSpan(9, 30, 0);
            Assert.Equal(0, raised);

            var ampm = picker.Children.OfType<System.Windows.Controls.ComboBox>().Last();   // hour, minute, AM or PM
            ampm.SelectedIndex = 1;                                                           // the user picks PM
            Assert.Equal(1, raised);
            Assert.Equal(new TimeSpan(21, 30, 0), picker.Time);
        });
    }
}
