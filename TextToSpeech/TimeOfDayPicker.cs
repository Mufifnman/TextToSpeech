using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TextToSpeech
{
    /// <summary>
    /// A time-of-day selector made of three drop-downs (hour, minute in 5-minute steps, AM or PM), so nobody has to type a
    /// time. The value is stored as 24-hour "HH:mm", the same format as before.
    /// </summary>
    public sealed class TimeOfDayPicker : StackPanel
    {
        private readonly ComboBox hour = new() { Width = 52, MinHeight = 24 };
        private readonly ComboBox minute = new() { Width = 52, MinHeight = 24, Margin = new Thickness(4, 0, 0, 0) };
        private readonly ComboBox ampm = new() { Width = 58, MinHeight = 24, Margin = new Thickness(4, 0, 0, 0) };
        private bool setting;

        public event Action? Changed;

        public TimeOfDayPicker(string accessibleName)
        {
            Orientation = Orientation.Horizontal;
            for (int h = 1; h <= 12; h++) hour.Items.Add(h.ToString(CultureInfo.InvariantCulture));
            for (int m = 0; m < 60; m += 5) minute.Items.Add(m.ToString("00", CultureInfo.InvariantCulture));
            ampm.Items.Add("AM");
            ampm.Items.Add("PM");
            AutomationProperties.SetName(hour, accessibleName + ", hour");
            AutomationProperties.SetName(minute, accessibleName + ", minute");
            AutomationProperties.SetName(ampm, accessibleName + ", AM or PM");
            Children.Add(hour);
            Children.Add(minute);
            Children.Add(ampm);
            foreach (var box in new[] { hour, minute, ampm })
            {
                box.SelectionChanged += (_, _) => { if (!setting) Changed?.Invoke(); };
            }
            Time = new TimeSpan(22, 0, 0);
        }

        /// <summary>The selected time of day.</summary>
        public TimeSpan Time
        {
            get
            {
                int h12 = int.Parse((string)hour.SelectedItem, CultureInfo.InvariantCulture);
                int m = int.Parse((string)minute.SelectedItem, CultureInfo.InvariantCulture);
                return new TimeSpan(h12 % 12 + (ampm.SelectedIndex == 1 ? 12 : 0), m, 0);
            }
            set
            {
                setting = true;
                try
                {
                    int h24 = Math.Clamp(value.Hours, 0, 23);
                    int h12 = h24 % 12 == 0 ? 12 : h24 % 12;
                    string m = value.Minutes.ToString("00", CultureInfo.InvariantCulture);
                    if (!minute.Items.Contains(m))
                    {
                        // A minute that is not a multiple of 5 (stored by an older version): keep it selectable, in order.
                        int at = 0;
                        while (at < minute.Items.Count && string.CompareOrdinal((string)minute.Items[at]!, m) < 0) at++;
                        minute.Items.Insert(at, m);
                    }
                    hour.SelectedItem = h12.ToString(CultureInfo.InvariantCulture);
                    minute.SelectedItem = m;
                    ampm.SelectedIndex = h24 >= 12 ? 1 : 0;
                }
                finally
                {
                    setting = false;
                }
            }
        }

        /// <summary>The time as stored: 24-hour "HH:mm".</summary>
        public string Value => Format(Time);

        public static string Format(TimeSpan time) => time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

        /// <summary>Reads a stored "H:mm" or "HH:mm"; false for anything else (empty, "10pm", out of range).</summary>
        public static bool TryParse(string? text, out TimeSpan time)
        {
            time = default;
            return !string.IsNullOrWhiteSpace(text)
                && TimeSpan.TryParseExact(text.Trim(), new[] { "h\\:mm", "hh\\:mm" }, CultureInfo.InvariantCulture, out time)
                && time >= TimeSpan.Zero && time < TimeSpan.FromHours(24);
        }
    }
}
