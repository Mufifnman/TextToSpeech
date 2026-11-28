using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace TextToSpeech
{
    /// <summary>
    /// The reading rules for agents (Claude Code and other API clients): whether they may read, turn taking and expiry.
    /// A window of its own, apart from the general settings. Every change is applied and saved straight away.
    /// </summary>
    public partial class AgentSettingsWindow : Window
    {
        private static readonly (string Value, string Label)[] AutoReadChoices =
        {
            ("off", "Off"),
            ("announce", "Say that it finished"),
            ("reply", "Read the reply"),
        };

        private static readonly (string Value, string Label)[] FocusChoices =
        {
            ("off", "Do nothing"),
            ("next", "Read it next"),
            ("now", "Read it now (interrupts)"),
        };

        private readonly AppSettings settings;
        private readonly bool loading = true;

        public AgentSettingsWindow(AppSettings settings)
        {
            InitializeComponent();
            this.settings = settings;

            enabledBox.IsChecked = settings.AgentReadingEnabled;
            headphonesBox.IsChecked = settings.AgentRequireHeadphones;
            frontBox.IsChecked = settings.AgentBringToFront;
            expireOnPromptBox.IsChecked = settings.AgentExpireOnPrompt;
            quietFrom = new TimeOfDayPicker("Quiet hours start");
            quietTo = new TimeOfDayPicker("Quiet hours end");
            quietHost.Children.Add(quietFrom);
            quietHost.Children.Add(new TextBlock { Text = "  to  ", VerticalAlignment = VerticalAlignment.Center });
            quietHost.Children.Add(quietTo);
            // Quiet hours are on when both stored times are valid; anything else (empty, or an old typo) is off, as it always was.
            TimeSpan qFrom = default, qTo = default;
            bool quietOn = TimeOfDayPicker.TryParse(settings.AgentQuietFrom, out qFrom) && TimeOfDayPicker.TryParse(settings.AgentQuietTo, out qTo);
            if (quietOn)
            {
                quietFrom.Time = qFrom;
                quietTo.Time = qTo;
            }
            else
            {
                quietFrom.Time = new TimeSpan(22, 0, 0);
                quietTo.Time = new TimeSpan(7, 0, 0);
            }
            quietEnabledBox.IsChecked = quietOn;
            quietHost.IsEnabled = quietOn;
            expireBox.IsChecked = settings.AgentPendingExpiryMinutes > 0;
            expiryHoursBox.Text = (settings.AgentPendingExpiryMinutes > 0 ? settings.AgentPendingExpiryMinutes / 60.0 : 4.0)
                .ToString("0.##", CultureInfo.CurrentCulture);
            expiryHoursBox.IsEnabled = expireBox.IsChecked == true;
            inboxDiskBox.IsChecked = settings.AgentInboxOnDisk;
            inboxExpireBox.IsChecked = settings.AgentInboxExpiryDays > 0;
            inboxDaysBox.Text = (settings.AgentInboxExpiryDays > 0 ? settings.AgentInboxExpiryDays : 30).ToString(CultureInfo.CurrentCulture);
            inboxDaysBox.IsEnabled = inboxExpireBox.IsChecked == true;
            foreach (var c in AutoReadChoices) autoReadBox.Items.Add(c.Label);
            foreach (var c in FocusChoices) focusBox.Items.Add(c.Label);
            autoReadBox.SelectedIndex = Math.Max(0, Array.FindIndex(AutoReadChoices, c => c.Value == settings.AgentAutoRead));
            focusBox.SelectedIndex = Math.Max(0, Array.FindIndex(FocusChoices, c => c.Value == settings.AgentFocusMode));

            foreach (CheckBox box in new[] { enabledBox, headphonesBox, frontBox, expireOnPromptBox, expireBox, quietEnabledBox, inboxDiskBox, inboxExpireBox }) box.Click += (_, _) => Changed();
            quietFrom.Changed += Changed;
            quietTo.Changed += Changed;
            foreach (TextBox box in new[] { expiryHoursBox, inboxDaysBox }) box.LostFocus += (_, _) => Changed();
            autoReadBox.SelectionChanged += (_, _) => Changed();
            focusBox.SelectionChanged += (_, _) => Changed();
            loading = false;
        }

        private readonly TimeOfDayPicker quietFrom;
        private readonly TimeOfDayPicker quietTo;

        private void Changed()
        {
            if (loading) return;
            settings.AgentReadingEnabled = enabledBox.IsChecked == true;
            settings.AgentRequireHeadphones = headphonesBox.IsChecked == true;
            settings.AgentBringToFront = frontBox.IsChecked == true;
            settings.AgentExpireOnPrompt = expireOnPromptBox.IsChecked == true;
            // Quiet hours: picked from drop-downs, stored as 24-hour HH:mm; empty (both) when switched off.
            bool quietOn = quietEnabledBox.IsChecked == true;
            quietHost.IsEnabled = quietOn;
            settings.AgentQuietFrom = quietOn ? quietFrom.Value : "";
            settings.AgentQuietTo = quietOn ? quietTo.Value : "";
            if (autoReadBox.SelectedIndex >= 0) settings.AgentAutoRead = AutoReadChoices[autoReadBox.SelectedIndex].Value;
            if (focusBox.SelectedIndex >= 0) settings.AgentFocusMode = FocusChoices[focusBox.SelectedIndex].Value;

            expiryHoursBox.IsEnabled = expireBox.IsChecked == true;
            if (expireBox.IsChecked != true)
            {
                settings.AgentPendingExpiryMinutes = 0;
            }
            else if (double.TryParse(expiryHoursBox.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out double hours) && hours >= 0.1 && hours <= 168)
            {
                settings.AgentPendingExpiryMinutes = (int)Math.Round(hours * 60);
            }
            else
            {
                // Not a usable number: keep the old value and show it again.
                int keep = settings.AgentPendingExpiryMinutes > 0 ? settings.AgentPendingExpiryMinutes : 240;
                settings.AgentPendingExpiryMinutes = keep;
                expiryHoursBox.Text = (keep / 60.0).ToString("0.##", CultureInfo.CurrentCulture);
            }

            settings.AgentInboxOnDisk = inboxDiskBox.IsChecked == true;
            inboxDaysBox.IsEnabled = inboxExpireBox.IsChecked == true;
            if (inboxExpireBox.IsChecked != true)
            {
                settings.AgentInboxExpiryDays = 0;
            }
            else if (int.TryParse(inboxDaysBox.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int days) && days >= 1 && days <= 365)
            {
                settings.AgentInboxExpiryDays = days;
            }
            else
            {
                int keep = settings.AgentInboxExpiryDays > 0 ? settings.AgentInboxExpiryDays : 30;
                settings.AgentInboxExpiryDays = keep;
                inboxDaysBox.Text = keep.ToString(CultureInfo.CurrentCulture);
            }
            settings.Save();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
