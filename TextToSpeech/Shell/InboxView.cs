using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using TextToSpeech.Api;
using TextToSpeech.Api.Arbitration;

namespace TextToSpeech.Shell
{
    /// <summary>How long since the user last touched the keyboard or mouse (Windows). Zero when Windows cannot say.</summary>
    internal static class UserIdle
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct LastInputInfo
        {
            public uint Size;
            public uint Time;
        }

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LastInputInfo info);

        public static TimeSpan Current()
        {
            try
            {
                var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
                if (!GetLastInputInfo(ref info))
                {
                    return TimeSpan.Zero;
                }
                uint now = unchecked((uint)Environment.TickCount);
                return TimeSpan.FromMilliseconds(unchecked(now - info.Time));
            }
            catch (Exception)
            {
                return TimeSpan.Zero;
            }
        }
    }

    /// <summary>
    /// Fills the inbox popup in the main window: one row per read kept during quiet hours, with Play and Dismiss,
    /// plus Play all, Clear all and "skip quiet hours for now". Built in code; the popup itself is in MainWindow.xaml.
    /// </summary>
    internal sealed class InboxView
    {
        private readonly Panel list;
        private readonly ArbitratedHost host;
        private readonly Action<string> status;

        public InboxView(Panel list, ArbitratedHost host, Action<string> status)
        {
            this.list = list;
            this.host = host;
            this.status = status;
        }

        /// <summary>A time for people: 12-hour with AM or PM, with the weekday when it was not today.</summary>
        public static string When(DateTimeOffset added, DateTimeOffset now)
        {
            var local = added.ToLocalTime();
            bool today = local.Date == now.ToLocalTime().Date;
            return local.ToString(today ? "h:mm tt" : "ddd h:mm tt", CultureInfo.InvariantCulture);
        }

        public static string Snippet(string text, int max = 160)
        {
            string one = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return one.Length <= max ? one : one.Substring(0, max).TrimEnd() + "...";
        }

        public void Render()
        {
            list.Children.Clear();
            var items = host.Inbox.Items;

            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var clear = SmallButton("Clear all", "Dismiss everything in the inbox", () => host.Inbox.Clear());
            var playAll = SmallButton("Play all", "Read everything, oldest first", () => Play(null));
            clear.IsEnabled = playAll.IsEnabled = items.Count > 0;
            DockPanel.SetDock(clear, Dock.Right);
            DockPanel.SetDock(playAll, Dock.Right);
            header.Children.Add(clear);
            header.Children.Add(playAll);
            header.Children.Add(new TextBlock
            {
                Text = items.Count == 0 ? "Inbox" : "Inbox (" + items.Count + ")",
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            list.Children.Add(header);

            var quiet = new Button
            {
                Content = host.QuietSkipped ? "Resume quiet hours" : "Skip quiet hours for now",
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = host.QuietSkipped ? "Quiet hours apply again right away" : "Reads play normally until quiet hours would end",
            };
            quiet.Click += (_, _) => ToggleQuiet();
            list.Children.Add(quiet);

            if (items.Count == 0)
            {
                var empty = new TextBlock { Text = "Nothing waiting. Reads that arrive during quiet hours are kept here.", TextWrapping = TextWrapping.Wrap };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "ThemeSubtle");
                list.Children.Add(empty);
                return;
            }
            var now = DateTimeOffset.UtcNow;
            foreach (var item in items)
            {
                list.Children.Add(Row(item, now));
            }
        }

        private UIElement Row(InboxItem item, DateTimeOffset now)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel();
            var who = new TextBlock { Text = item.Source + "  " + When(item.Added, now), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            who.SetResourceReference(TextBlock.ForegroundProperty, "ThemeSubtle");
            text.Children.Add(who);
            text.Children.Add(new TextBlock { Text = Snippet(item.Text), TextWrapping = TextWrapping.Wrap, MaxHeight = 56 });
            row.Children.Add(text);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            buttons.Children.Add(SmallButton("Play", "Read this now", () => Play(item.Id)));
            buttons.Children.Add(SmallButton("Dismiss", "Remove it without reading", () => host.Inbox.Remove(item.Id)));
            Grid.SetColumn(buttons, 1);
            row.Children.Add(buttons);
            return row;
        }

        private static Button SmallButton(string text, string tip, Action click)
        {
            var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(4, 0, 0, 0) };
            b.Click += (_, _) => click();
            return b;
        }

        private void Play(string? id)
        {
            try
            {
                host.PlayInboxAsync(id).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                global::TextToSpeech.Core.Diagnostics.AppLog.Warn("Could not play the inbox item", ex);
                status("Could not play that inbox item. Details are in the log.");
            }
        }

        private void ToggleQuiet()
        {
            try
            {
                if (host.QuietSkipped)
                {
                    host.ResumeQuietHoursAsync().GetAwaiter().GetResult();
                }
                else
                {
                    host.SkipQuietHoursAsync().GetAwaiter().GetResult();
                }
            }
            catch (ApiException ex)
            {
                status(ex.Message);
            }
            Render();
        }
    }
}
