using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using TextToSpeech.Speech;
using TextToSpeech.Core.Reading;

using System.Windows.Controls;
using TextToSpeech.Hotkeys;
using TextToSpeech.Api;
using TextToSpeech.Core.Shell;
using TextToSpeech.Shell;


namespace TextToSpeech
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// 
    /// The text being read lives in <see cref="ReadingDocument"/> (TextToSpeech.Core); this
    /// class only turns document positions into speech and user input into document moves.
    /// </summary>
    public partial class MainWindow : System.Windows.Window, IRegionReader
    {
        // objects
        readonly VoiceCatalog catalog = new VoiceCatalog();
        readonly AppSettings settings = AppSettings.Load();
        readonly ReadingDocument document = new ReadingDocument();

        // Reading itself (play, pause, jump, voices, the pause between sentences) lives in ReadingController
        // (TextToSpeech.Core). The window only turns clicks into commands and shows the state.
        readonly ReadingController reading;

        VoiceInfo? selectedVoice
        {
            get => reading.Voice;
            set => reading.Voice = value;
        }

        int rate = 4;
        FilterSettings filterSettings = FilterSettingsStore.Load();

        public MainWindow()
        {
            this.FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
            InitializeComponent();
            // Remember how the keyboard focus got where it is: a mouse click on a button must not leave Space and the arrows
            // pressing that button (Space keeps meaning play/pause); Tab/arrow navigation to a control keeps them for the control.
            AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => keyboardNavigating = false), true);

            reading = new ReadingController(
                document,
                engineFor: catalog.EngineFor,
                fallbackVoice: () => catalog.DefaultFallbackVoice,
                clearPreparedAudio: catalog.ClearUpcoming,
                post: action => Dispatcher.BeginInvoke(action),
                delay: Task.Delay)
            {
                GapMs = settings.SentenceGapMs,
            };
            reading.StateChanged += UpdatePauseButton;
            reading.StateChanged += UpdatePlayAllButton;
            document.ContentChanged += (_, _) => UpdatePlayAllButton();
            reading.PlayAll = settings.PlayAllByDefault;
            __ReadListDisplay__.TextSize = Math.Clamp(settings.MainTextSize, 10, 40);
            __ReadListDisplay__.ShowRaw = settings.ShowRawText;
            __ReadListDisplay__.LineClicked += (first, last) => reading.PlayRange(first, last);
            __ReadListDisplay__.ZoomRequested += step => SetMainTextSize(settings.MainTextSize + step);
            reading.SentenceStarting += OnSentenceStarting;
            autoClearTimer.Tick += AutoClearTick;
            reading.Finished += OnReadingFinished;
            reading.StateChanged += () => { if (reading.IsPlaying) autoClearTimer.Stop(); };
            reading.Notice += message => statusText.Text = message;
            reading.VoiceFellBack += _ => BuildVoiceMenu();

            SetSpeed(settings.Rate, save: false);
            SetVolume(settings.Volume, save: false);
            speedSlider.ValueChanged += (_, e) => { if (!updatingSpeedUi) SetSpeed((int)Math.Round(e.NewValue)); };
            volumeSlider.PreviewMouseWheel += (_, e) => { SetVolume(volume + (e.Delta > 0 ? VolumeStep : -VolumeStep)); e.Handled = true; };
            volumeSlider.ValueChanged += (_, e) => { if (!updatingVolumeUi) SetVolume((int)Math.Round(e.NewValue)); };
            RefreshVoices();
            __ReadListDisplay__.Document = document;
            document.ContentChanged += (_, _) => UpdateBringBackVisibility();
            UpdateBringBackVisibility();
            __ReadListDisplay__.WordClicked += reading.JumpTo;

            CustomFilterManager.Reload();
            BuildFiltersMenu();
            RegionReader = this;
            SourceInitialized += (_, _) => { SetupHotkeys(); ApplyWindowSettings(); SetupShell(); };
            StateChanged += Window_StateChanged;
            StateChanged += (_, _) => UpdateFullWindowShown();
            Activated += (_, _) => UpdateFullWindowShown();
            Deactivated += (_, _) => UpdateFullWindowShown();
            IsVisibleChanged += (_, _) => UpdateFullWindowShown();
            Closing += MainWindow_Closing;
            reading.StateChanged += OnReadingStateForShell;
            reading.Cleared += () => { popupPolicy.Cleared(); RefreshPopup(); };
            popupTimer.Tick += (_, _) => { popupTimer.Stop(); RefreshPopup(); };
            ThemeManager.Changed += () => popup?.RefreshTheme();
            Activated += (_, _) => raise.Activated();
            PreviewMouseDown += (_, _) => raise.UserInteracted();
            ThemeManager.Changed += () => __ReadListDisplay__.RefreshTheme();
            Closed += (_, _) =>
            {
                popupTimer.Stop();
                popup?.Close();
                tray?.Dispose();
                api?.Dispose();
                reading.Dispose();
                hotkeys?.Dispose();
                catalog.Dispose();
                Application.Current.Shutdown();   // the app only exits explicitly (ShutdownMode.OnExplicitShutdown)
            };
        }

        // ---- always-on mode: tray icon, reading popup, close-to-tray, local API ----
        readonly PopupPolicy popupPolicy = new();
        readonly System.Windows.Threading.DispatcherTimer popupTimer = new();
        ReadingPopupWindow? popup;
        TrayIcon? tray;
        LocalApiService? api;

        // The app brought a window up that was hidden in the tray (not just minimized): put it back there afterwards.
        bool hiddenBeforeRaise;

        private void MarkRaisedByApp()
        {
            hiddenBeforeRaise = !IsVisible;
            raise.AppRaised();
        }

        /// <summary>
        /// Opens the full window because the user asked for it (popup button, tray, a second launch). It is not
        /// marked as raised by the app, so nothing minimizes or hides it afterwards except the user.
        /// </summary>
        public void ShowFullWindow()
        {
            BringToFront();
            raise.UserInteracted();
            UpdateFullWindowShown();
        }

        private void SetupShell()
        {
            // Reads that arrive during quiet hours are kept here (and saved to disk unless that is switched off).
            var inbox = new global::TextToSpeech.Api.Arbitration.QuietInbox(settings.AgentInboxOnDisk ? InboxStorage.Load() : null,
                items => { if (settings.AgentInboxOnDisk) InboxStorage.Save(items); });
            api = new LocalApiService(reading, BuildAppControl(), Dispatcher, () => settings.ToReadPolicy(), inbox);
            api.Agents.InboxExpiry = () => settings.AgentInboxExpiryDays > 0 ? TimeSpan.FromDays(settings.AgentInboxExpiryDays) : null;
            inboxView = new InboxView(inboxList, api.Agents, message => statusText.Text = message);
            inbox.Changed += UpdateInboxUi;
            inboxTimer.Interval = TimeSpan.FromSeconds(2);
            inboxTimer.Tick += (_, _) => InboxTick();
            inboxTimer.Start();
            api.Host.Event += e => { if (e.Type.StartsWith("handoff")) RefreshPopup(); };

            tray = new TrayIcon(new TrayActions(
                ShowWindow: ShowFullWindow,
                PlayPause: PlayOrPause,
                Skip: () => reading.Skip(),
                Back: () => reading.Rewind(),
                Stop: () => reading.Pause(),
                SetShowPopup: on => { settings.ShowReadingPopup = on; settings.Save(); ApplyShellSettings(); },
                SetStartWithWindows: on => { settings.StartWithWindows = on; settings.Save(); ApplyShellSettings(); },
                OpenInbox: OpenInbox,
                ToggleQuietSkip: ToggleQuietSkip,
                Exit: App.ExitApp),
                settings.ShowReadingPopup, settings.StartWithWindows);

            ApplyShellSettings();
            UpdateFullWindowShown();
            UpdateInboxUi();
        }

        // ---- inbox: reads kept during quiet hours ----
        readonly System.Windows.Threading.DispatcherTimer inboxTimer = new();
        readonly global::TextToSpeech.Api.Arbitration.InboxNotifier inboxNotifier = new();
        InboxView? inboxView;

        /// <summary>Opens the full window with the inbox list showing (tray item and hotkey).</summary>
        private void OpenInbox()
        {
            ShowFullWindow();
            Dispatcher.BeginInvoke(new Action(() => { inboxView?.Render(); inboxPopup.IsOpen = true; }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void InboxButton_Click(object sender, RoutedEventArgs e)
        {
            inboxView?.Render();
            inboxPopup.IsOpen = true;
        }

        private void ToggleQuietSkip()
        {
            if (api == null) return;
            try
            {
                if (api.Agents.QuietSkipped) api.Agents.ResumeQuietHoursAsync().GetAwaiter().GetResult();
                else api.Agents.SkipQuietHoursAsync().GetAwaiter().GetResult();
            }
            catch (ApiException ex)
            {
                tray?.ShowHint("Quiet hours", ex.Message);
            }
            UpdateInboxUi();
        }

        /// <summary>Refreshes the count on the button, the tray tooltip and menu, and the list when it is open.</summary>
        private void UpdateInboxUi()
        {
            UpdateInboxCount();
            if (inboxPopup.IsOpen) inboxView?.Render();   // only on a real change: redrawing under the mouse would lose clicks
        }

        private void UpdateInboxCount()
        {
            if (api == null) return;
            int waiting = api.Agents.Inbox.Count;
            inboxCountText.Text = waiting == 0 ? "" : waiting.ToString();
            tray?.SetInbox(waiting, api.Agents.QuietSkipped);
        }

        /// <summary>Every two seconds: drop expired items (if expiry is on) and ping once when the user is back after quiet hours.</summary>
        private void InboxTick()
        {
            if (api == null) return;
            api.Agents.Inbox.ExpireOlderThan(settings.AgentInboxExpiryDays > 0 ? TimeSpan.FromDays(settings.AgentInboxExpiryDays) : null);
            if (inboxNotifier.ShouldNotify(api.Agents.Inbox.Count, api.Agents.QuietHoursNow, UserIdle.Current()))
            {
                System.Media.SystemSounds.Asterisk.Play();
                int n = api.Agents.Inbox.Count;
                tray?.ShowHint(n == 1 ? "1 read waiting" : n + " reads waiting", "Open the inbox from the tray icon or with " + hotkeySettings.GetOpenInbox() + ".");
            }
            UpdateInboxCount();   // the skip-quiet state can end by itself, so the tray text is refreshed too
        }

        /// <summary>Applies the tray, popup, start-with-Windows and local API settings (also called when Settings changes).</summary>
        private void ApplyShellSettings()
        {
            reading.ClearOnNewText = settings.ClearOnNextRequest;
            popupPolicy.Enabled = settings.ShowReadingPopup;
            popupPolicy.AutoHide = settings.PopupAutoHide;
            popupPolicy.KeepOpenWhenPaused = settings.PopupKeepOpenWhenPaused;
            // The popup never goes before the text clears: it lingers for the longer of the auto-clear delay and "stay open".
            int linger = Math.Max(settings.AutoClearAfterReading || settings.ClearOnNextRequest ? Math.Clamp(settings.AutoClearDelaySeconds, 1, 60) : 0, Math.Clamp(settings.PopupStayOpenSeconds, 0, 120));
            popupPolicy.Linger = linger > 0 ? TimeSpan.FromSeconds(linger) : PopupPolicy.Grace;
            popupPolicy.ShowWhenWindowUnfocused = settings.ShowPopupWhenWindowUnfocused;
            StartupRegistration.Apply(settings.StartWithWindows);
            tray?.SetChecks(settings.ShowReadingPopup, settings.StartWithWindows);
            ApplyApiSetting();
            RefreshPopup();
        }

        private void ApplyApiSetting()
        {
            if (api == null)
            {
                return;
            }
            try
            {
                if (settings.ApiEnabled && !api.IsRunning)
                {
                    api.Start(settings.ApiPort);
                }
                else if (!settings.ApiEnabled && api.IsRunning)
                {
                    api.Stop();
                }
            }
            catch (Exception ex)
            {
                global::TextToSpeech.Core.Diagnostics.AppLog.Warn("Local API could not start", ex);
                statusText.Text = "The local API could not start. Details are in the log.";
            }
        }

        private IAppControl BuildAppControl() => new AppControlAdapter
        {
            Voices = () => catalog.Voices.Select(v => new VoiceDto(v.Id, v.DisplayName, v.EngineName, v.IsNeural)).ToList(),
            SelectVoice = id =>
            {
                var voice = catalog.Voices.FirstOrDefault(v => v.Id == id);
                if (voice == null) return false;
                SelectVoice(voice);
                return true;
            },
            GetRate = () => rate,
            ApplyRate = r => SetSpeed(r),
            GetVolume = () => volume,
            ApplyVolume = v => SetVolume(v),
            GetWindow = CurrentWindowDto,
            Popup = _ => RefreshPopup(),
            Filter = text => { Filters.ApplyClipboardFilters(ref text, filterSettings); return text; },
            GetMarkdown = () => settings.FormatMarkdown,
            GetPlayAllDefault = () => settings.PlayAllByDefault,
        };

        private WindowDto CurrentWindowDto()
        {
            bool full = IsVisible && WindowState != System.Windows.WindowState.Minimized;
            string mode = full ? "full" : popup?.IsVisible == true ? "popup" : "hidden";
            return new WindowDto(mode, full && !raise.RaisedByApp);
        }

        /// <summary>The close button hides to the tray (if that setting is on); only Exit or Windows shutdown really closes.</summary>
        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (App.IsExiting || !settings.CloseToTray)
            {
                return;
            }
            e.Cancel = true;
            Hide();
            if (!settings.TrayHintShown)
            {
                settings.TrayHintShown = true;
                settings.Save();
                tray?.ShowHint("Text to Speech is still running", "It lives in the tray. Click the icon to open it, or choose Exit from its menu.");
            }
        }

        private void UpdateFullWindowShown()
        {
            popupPolicy.FullWindowFocused = IsActive;
            popupPolicy.FullWindowShown = IsVisible && WindowState != System.Windows.WindowState.Minimized;
            RefreshPopup();
        }

        private void OnReadingStateForShell()
        {
            popupPolicy.ReadingChanged(reading.IsPlaying, !document.IsAtEnd || reading.PausedAt != null);
            RefreshPopup();
        }

        private void RefreshPopup()
        {
            bool playing = reading.IsPlaying;
            bool unread = !document.IsAtEnd || reading.PausedAt != null;   // waiting at the last question counts as unread
            var handoffs = api?.Host.OpenHandoffSources ?? Array.Empty<string>();
            popupPolicy.HandoffOpen = handoffs.Count > 0;

            tray?.SetState(playing ? "Text to Speech: reading" : unread ? "Text to Speech: paused" : "Text to Speech", playing);

            if (popupPolicy.IsVisible(playing, unread))
            {
                var p = popup ??= CreatePopup();
                if (handoffs.Count > 0)
                {
                    p.SetInfo("Waiting for " + string.Join(", ", handoffs.Distinct()) + " to return the rest...", canTakeBack: true);
                }
                else
                {
                    var active = api?.Host.Snapshot().ActiveSession;
                    p.SetInfo(active != null && active.Id != "ui" ? "From " + active.Source : null, canTakeBack: false);
                }
                p.SetPlaying(playing);
                p.SetPlayAll(HasPausePoints(), reading.PlayAll);
                p.SetRaw(HasFormatting(), rawView);
                p.SetPreview(previewingPopup);
                p.SetAutoSend(settings.AutoSendReply);
                p.ShowPopup();
                if (p.IsReplyOpen)
                {
                    // The question moved on, or was answered another way (Play, Clear): follow it, or close the box.
                    // Between two pause points reading is speaking and nothing waits: keep the box (and what was dictated) then.
                    var waiting = api?.Host.Snapshot().ReplyWaiting;
                    if (waiting != null) p.SetReplyPrompt(ReplyPrompt(waiting));
                    else if (!playing) EndReply(p);
                }
            }
            else
            {
                popup?.HidePopup();
            }

            if (popupPolicy.TimeUntilRecheck() is { } wait)
            {
                popupTimer.Interval = wait + TimeSpan.FromMilliseconds(50);
                popupTimer.Start();
            }
        }

        // ---- voice replies: the reply box in the popup, and Handy's recording ----
        private bool handyRecording;
        private string replyPrompt = "";
        private readonly DictationSubmitGate submitGate = new();
        private readonly System.Windows.Threading.DispatcherTimer submitTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

        private static string ReplyPrompt(ReplyWaitingDto waiting) =>
            string.IsNullOrWhiteSpace(waiting.Label) ? "Reply to " + waiting.Source : "Reply to " + waiting.Source + ": " + waiting.Label;

        /// <summary>
        /// The reply hotkey. First press: opens the reply box for the question a program is waiting on and starts Handy.
        /// Second press: stops Handy, waits for what it heard to land in the box, and sends the reply (Enter still works at any
        /// time). If Handy was not recording, the second press just sends what is in the box. Nothing is typed into any other window.
        /// </summary>
        private void ReplyHotkey()
        {
            if (popup is { IsReplyOpen: true } open)
            {
                if (!handyRecording)
                {
                    open.SubmitReply();
                    return;
                }
                if (!ToggleHandy())
                {
                    open.SetReplyPrompt(replyPrompt + "  (could not stop Handy: press its own key, then Enter)");
                    return;
                }
                handyRecording = false;
                open.SetReplyPrompt(replyPrompt + "  (finishing dictation...)");
                submitGate.Begin(DateTimeOffset.UtcNow, open.ReplyText);
                submitTimer.Tick -= SubmitTimerTick;
                submitTimer.Tick += SubmitTimerTick;
                submitTimer.Start();
                return;
            }
            var waiting = api?.Host.Snapshot().ReplyWaiting;
            if (waiting == null)
            {
                statusText.Text = api == null || !api.IsRunning
                    ? "Voice reply: the local API is off (Settings, Tray and background)."
                    : "Nothing is waiting for a reply.";
                return;
            }
            popupPolicy.KeepForReply = true;
            replyPrompt = ReplyPrompt(waiting);
            var p = popup ??= CreatePopup();
            p.ShowPopup();
            p.OpenReply(replyPrompt);
            handyRecording = ToggleHandy();
            if (!handyRecording)
            {
                p.SetReplyPrompt(ReplyPrompt(waiting) + "  (start Handy yourself, or type)");
            }
        }

        private void SubmitTimerTick(object? sender, EventArgs e)
        {
            if (popup is not { IsReplyOpen: true } open)
            {
                submitGate.Cancel();
                submitTimer.Stop();
                return;
            }
            switch (submitGate.Poll(DateTimeOffset.UtcNow, open.ReplyText))
            {
                case DictationStep.Submit:
                    submitTimer.Stop();
                    open.SubmitReply();
                    break;
                case DictationStep.GiveUp:
                    submitTimer.Stop();
                    open.SetReplyPrompt(replyPrompt + "  (nothing was heard: type, or press the key to try again)");
                    break;
            }
        }

        /// <summary>Sends the typed or dictated text to the caller that asked, and closes the box.</summary>
        private void SendReply(string text)
        {
            try
            {
                api!.Host.SubmitReplyAsync(new ReplyRequest(text, null, null)).GetAwaiter().GetResult();
            }
            catch (ApiException ex)
            {
                popup?.SetReplyPrompt("Not sent: " + ex.Message);
                statusText.Text = "Voice reply not sent: " + ex.Message;
                if (ex.Code == "no_reply_expected" && popup != null) EndReply(popup);
                return;
            }
            if (popup != null) EndReply(popup);
        }

        private void EndReply(ReadingPopupWindow p)
        {
            submitGate.Cancel();
            submitTimer.Stop();
            if (handyRecording)
            {
                RunHandy("--cancel");   // still recording: throw the recording away, so nothing is pasted into another window
                handyRecording = false;
            }
            p.CloseReply();
            popupPolicy.KeepForReply = false;
            RefreshPopup();
        }

        /// <summary>Starts or stops Handy's recording with its own command line. False when Handy could not be found or started.</summary>
        private bool ToggleHandy() => RunHandy("--toggle-transcription");

        private bool RunHandy(string argument)
        {
            string? exe = FindHandy();
            if (exe == null)
            {
                statusText.Text = "Handy.exe not found: press Handy's own key, or set HandyPath in the app settings file.";
                return false;
            }
            try
            {
                using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, argument)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                return true;
            }
            catch (Exception ex)
            {
                global::TextToSpeech.Core.Diagnostics.AppLog.Warn("Could not start Handy", ex);
                statusText.Text = "Could not start Handy. Details are in the log.";
                return false;
            }
        }

        private string? FindHandy()
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(settings.HandyPath)) candidates.Add(settings.HandyPath);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            candidates.Add(System.IO.Path.Combine(local, "Handy", "handy.exe"));
            candidates.Add(System.IO.Path.Combine(local, "Programs", "Handy", "handy.exe"));
            candidates.Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Handy", "handy.exe"));
            return candidates.FirstOrDefault(System.IO.File.Exists);
        }

        private readonly System.Windows.Threading.DispatcherTimer resizeHoldTimer = new() { Interval = TimeSpan.FromSeconds(3) };
        private bool previewingPopup;

        private ReadingPopupWindow CreatePopup()
        {
            resizeHoldTimer.Tick -= ResizeHoldElapsed;
            resizeHoldTimer.Tick += ResizeHoldElapsed;
            var p = new ReadingPopupWindow(document, new PopupActions(
                Back: () => reading.Rewind(),
                PlayPause: PlayOrPause,
                Skip: () => reading.Skip(),
                Clear: () => reading.Clear(),
                ResizeStarted: () => { resizeHoldTimer.Stop(); popupPolicy.KeepForResize = true; },
                ResizeCompleted: (w, h) =>
                {
                    settings.PopupMaxWidth = w;
                    settings.PopupMaxHeight = h;
                    settings.Save();
                    resizeHoldTimer.Stop();
                    resizeHoldTimer.Start();   // the popup may hide again after a short wait, like after reading
                },
                JumpTo: (sentence, word) => reading.JumpTo(sentence, word),
                OpenFullWindow: ShowFullWindow,
                Dismiss: () => { popupPolicy.Dismiss(); RefreshPopup(); },
                TakeBack: () => { api?.Host.ReleaseAllHandoffs(); RefreshPopup(); },
                TogglePlayAll: TogglePlayAll,
                PlayLine: (first, last) => reading.PlayRange(first, last),
                ToggleRaw: ToggleRawView,
                SendReply: SendReply,
                CancelReply: () => { if (popup != null) EndReply(popup); }));
            p.SetAutoSend(settings.AutoSendReply);
            p.SetPanelOpacity(Math.Clamp(settings.PopupOpacity, 0.3, 1.0));
            p.SetTextSize(settings.PopupTextSize);
            p.SetMaxSize(settings.PopupMaxWidth, settings.PopupMaxHeight);
            return p;
        }

        /// <summary>Rebuilds the voice menu from what is installed, keeping the current choice if it still exists.</summary>
        private void RefreshVoices()
        {
            catalog.Refresh();
            string? wanted = selectedVoice?.Id ?? settings.VoiceId;
            selectedVoice = catalog.PickInitial(wanted);
            catalog.EngineFor(selectedVoice).Prewarm(selectedVoice);
            BuildVoiceMenu();
            if (catalog.LastError != null) statusText.Text = catalog.LastError;
        }

        /// <summary>One checkable item per voice (neural first, then Windows), then "More voices...".</summary>
        private void BuildVoiceMenu()
        {
            voiceMenu.Items.Clear();
            PopupMenus.AddHeading(voiceMenu, "Voice");
            foreach (VoiceInfo voice in catalog.Voices)
            {
                var item = new MenuItem
                {
                    Header = voice.DisplayName,
                    IsCheckable = true,
                    IsChecked = selectedVoice?.Id == voice.Id,
                    Tag = voice,
                };
                item.Click += VoiceMenuItem_Click;
                voiceMenu.Items.Add(item);
            }
            if (voiceMenu.Items.Count > 0) voiceMenu.Items.Add(new Separator());
            var more = new MenuItem { Header = "More voices..." };
            more.Click += MoreVoices_Click;
            voiceMenu.Items.Add(more);
            voiceButton.ToolTip = selectedVoice != null ? "Voice: " + selectedVoice.DisplayName : "Choose the voice";
        }

        private void FiltersButton_Click(object sender, RoutedEventArgs e) =>
            PopupMenus.Open(filtersMenu, filtersButton, System.Windows.Controls.Primitives.PlacementMode.Top);

        private void VoiceButton_Click(object sender, RoutedEventArgs e) =>
            PopupMenus.Open(voiceMenu, voiceButton, System.Windows.Controls.Primitives.PlacementMode.Top);

        private void VoiceMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (((MenuItem)sender).Tag is VoiceInfo v)
            {
                SelectVoice(v);
            }
        }

        private void SelectVoice(VoiceInfo v)
        {
            selectedVoice = v;
            catalog.EngineFor(v).Prewarm(v);
            settings.VoiceId = v.Id;
            settings.Save();
            BuildVoiceMenu(); // refresh the check mark; takes effect from the next sentence
        }

        private void MoreVoices_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new VoiceDownloadWindow { Owner = this };
            dialog.ShowDialog();
            RefreshVoices();
        }

        // One submenu per FilterRegistry group, one checkable item per filter.
        private void BuildFiltersMenu()
        {
            filtersMenu.Items.Clear();
            PopupMenus.AddHeading(filtersMenu, "Filters");
            // A group like "Web/Links" nests: submenu Web, then submenu Links.
            foreach (var filter in FilterRegistry.All)
            {
                ItemsControl parent = filtersMenu;
                foreach (string part in filter.Group.Split('/', '\\').Select(g => g.Trim()).Where(g => g.Length > 0))
                {
                    var next = parent.Items.OfType<MenuItem>().FirstOrDefault(m => m.Tag == null && m.Items.Count > 0 && (m.Header as string) == part);
                    if (next == null)
                    {
                        next = new MenuItem { Header = part };
                        parent.Items.Add(next);
                    }
                    parent = next;
                }
                var item = new MenuItem
                {
                    Header = filter.Label,
                    IsCheckable = true,
                    StaysOpenOnClick = true,
                    IsChecked = filterSettings.IsEnabled(filter.Id),
                    Tag = filter.Id,
                };
                item.Click += FilterMenuItem_Click;
                parent.Items.Add(item);
            }
            AddCustomFilterCommands();
        }

        // ---- custom filters (editor and files live in CustomFilters/ and FilterEditorWindow) ----

        private void AddCustomFilterCommands()
        {
            filtersMenu.Items.Add(new Separator());
            var add = new MenuItem { Header = "+ New filter..." };
            add.Click += (_, _) => OpenFilterEditor(null);
            filtersMenu.Items.Add(add);

            if (CustomFilterManager.Entries.Count > 0)
            {
                var edit = new MenuItem { Header = "Edit a filter" };
                foreach (var entry in CustomFilterManager.Entries)
                {
                    var item = new MenuItem
                    {
                        Header = entry.IsUsable ? entry.DisplayName : entry.DisplayName + " (has a problem)",
                        ToolTip = entry.Error,
                    };
                    var chosen = entry;
                    item.Click += (_, _) => OpenFilterEditor(chosen);
                    edit.Items.Add(item);
                }
                filtersMenu.Items.Add(edit);
            }

            var reload = new MenuItem { Header = "Reload filter files" };
            reload.Click += (_, _) => ReloadCustomFilters();
            filtersMenu.Items.Add(reload);

            var open = new MenuItem { Header = "Open filters folder" };
            open.Click += (_, _) => OpenFiltersFolder();
            filtersMenu.Items.Add(open);

            int problems = CustomFilterManager.Problems.Count();
            if (problems > 0)
            {
                filtersMenu.Items.Add(new MenuItem
                {
                    Header = problems + (problems == 1 ? " filter file has a problem and is skipped" : " filter files have problems and are skipped"),
                    IsEnabled = false,
                    ToolTip = string.Join("\n", CustomFilterManager.Problems.Select(p => Path.GetFileName(p.FilePath) + ": " + p.Error)),
                });
            }
        }


        private void OpenFilterEditor(Core.CustomFilters.CustomFilterEntry? entry)
        {
            if (entry != null && entry.Set == null)
            {
                // The file could not even be read as a filter: let the person fix it by hand.
                OpenFiltersFolder();
                return;
            }
            string sample = textbox.Text ?? "";
            if (sample.Length > 3000) sample = sample.Substring(0, 3000);
            var editor = new FilterEditorWindow(CustomFilterManager.Library, entry, sample) { Owner = this };
            editor.ShowDialog();
            if (editor.Changed) ReloadCustomFilters();
        }

        private void ReloadCustomFilters()
        {
            CustomFilterManager.Reload();
            BuildFiltersMenu();
        }

        private void OpenFiltersFolder()
        {
            try
            {
                Directory.CreateDirectory(CustomFilterManager.Library.Folder);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(CustomFilterManager.Library.Folder) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                global::TextToSpeech.Core.Diagnostics.AppLog.Warn("Could not open the filters folder", ex);
                MessageBox.Show(this, "Could not open the filters folder. Details are in the log.", "Filters", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void FilterMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var item = (MenuItem)sender;
            filterSettings.SetEnabled((string)item.Tag, item.IsChecked);
            FilterSettingsStore.Save(filterSettings);
        }

        // ---- global hotkeys (logic lives in the Hotkeys folder) ----
        HotkeySettings hotkeySettings = HotkeySettings.Load();
        GlobalHotkeyManager hotkeys;

        /// <summary>Set by the region-OCR overlay work; until then the hotkey uses the Read Image button flow.</summary>
        public IRegionReader RegionReader { get; set; }

        // Hotkeys another app already owns (shown in the title and in Settings).
        private readonly List<string> failedHotkeys = new();

        private string? HotkeyConflicts() =>
            failedHotkeys.Count == 0 ? null : "In use by another app: " + string.Join(", ", failedHotkeys);

        private void SetupHotkeys()
        {
            hotkeys ??= new GlobalHotkeyManager(this);
            hotkeys.UnregisterAll();
            failedHotkeys.Clear();
            var failed = failedHotkeys;
            if (!hotkeys.Register(hotkeySettings.GetReadSelection(), () => _ = ReadSelectionHotkey(showWindow: false)))
                failed.Add(hotkeySettings.GetReadSelection().ToString());
            if (!hotkeys.Register(hotkeySettings.GetReadSelectionAndShow(), () => _ = ReadSelectionHotkey(showWindow: true)))
                failed.Add(hotkeySettings.GetReadSelectionAndShow().ToString());
            if (!hotkeys.Register(hotkeySettings.GetSummonWindow(), BringToFront))
                failed.Add(hotkeySettings.GetSummonWindow().ToString());
            if (!hotkeys.Register(hotkeySettings.GetReadRegion(), () => _ = ReadRegionHotkey(showWindow: true)))
                failed.Add(hotkeySettings.GetReadRegion().ToString());
            if (!hotkeys.Register(hotkeySettings.GetReadRegionQuiet(), () => _ = ReadRegionHotkey(showWindow: false)))
                failed.Add(hotkeySettings.GetReadRegionQuiet().ToString());
            if (!hotkeys.Register(hotkeySettings.GetPlayPause(), PlayOrPause))
                failed.Add(hotkeySettings.GetPlayPause().ToString());
            if (!hotkeys.Register(hotkeySettings.GetClearAll(), () => ClearList()))
                failed.Add(hotkeySettings.GetClearAll().ToString());
            if (!hotkeys.Register(hotkeySettings.GetReplyByVoice(), ReplyHotkey))
                failed.Add(hotkeySettings.GetReplyByVoice().ToString());
            if (!hotkeys.Register(hotkeySettings.GetOpenInbox(), OpenInbox))
                failed.Add(hotkeySettings.GetOpenInbox().ToString());
            if (failed.Count > 0)
            {
                Title = "Text to Speech (hotkey in use by another app: " + string.Join(", ", failed) + ")";
            }
            else
            {
                Title = "Text to Speech";
            }
        }

        private void BringToFront()
        {
            if (WindowState == System.Windows.WindowState.Minimized)
                WindowState = System.Windows.WindowState.Normal;
            Show();
            Topmost = true;   // reliable way to beat foreground-lock rules
            Topmost = false;
            Activate();
            Focus();
        }

        // Set when the app brought a hidden window up for this read (hotkey or "bring up while playing");
        // the window goes back down when reading ends, unless the user took over the window meanwhile.
        readonly RaiseTracker raise = new(() => DateTime.UtcNow);

        private async Task ReadSelectionHotkey(bool showWindow)
        {
            string text = await SelectionCapture.GetSelectedTextAsync();
            if (text == null) return;
            if (showWindow)
            {
                // Only re-minimize if the window wasn't already up (if the user had it open, leave it alone).
                if (WindowState == System.Windows.WindowState.Minimized || !IsVisible) MarkRaisedByApp();
                ignoreClipboardGrabUntil = DateTime.UtcNow.AddSeconds(2);
                BringToFront();
            }
            QueueTextAndRead(text);
        }

        private async Task ReadRegionHotkey(bool showWindow)
        {
            if (RegionReader == null)
            {
                ImageRead(this, new RoutedEventArgs());
                return;
            }
            // The overlay shows alone during the drag; the window policy applies only once there is text to read.
            string text = await RegionReader.SelectRegionAndReadAsync();
            if (string.IsNullOrWhiteSpace(text)) return;
            if (showWindow)
            {
                // Same as the read-selection hotkey: only put the window away afterwards if the app brought it up.
                if (WindowState == System.Windows.WindowState.Minimized || !IsVisible) MarkRaisedByApp();
                ignoreClipboardGrabUntil = DateTime.UtcNow.AddSeconds(2);
                BringToFront();
            }
            QueueTextAndRead(text);
        }

        private void QueueTextAndRead(string text)
        {
            Filters.ApplyClipboardFilters(ref text, filterSettings);
            textbox.Text = text;
            ReadText(this, new RoutedEventArgs());
        }


        // ---- the editable box: one line while idle, the whole window while you edit ----
        private const double OneLineHeight = 30;
        private bool inputExpanded = false;

        private void SetInputExpanded(bool expanded)
        {
            if (inputExpanded == expanded)
            {
                return;
            }
            inputExpanded = expanded;
            UpdateBringBackVisibility();
            if (expanded)
            {
                shrinkInput.Visibility = Visibility.Visible;
                readingRow.Height = new GridLength(OneLineHeight); // reading pane keeps one line
                inputRow.Height = new GridLength(1, GridUnitType.Star);
                textbox.MaxHeight = double.PositiveInfinity;
            }
            else
            {
                shrinkInput.Visibility = Visibility.Collapsed;
                readingRow.Height = new GridLength(1, GridUnitType.Star);
                inputRow.Height = GridLength.Auto;
                textbox.MaxHeight = 34;
            }
        }

        /// <summary>
        /// The bring-back arrows sit on the reading pane. They show while the edit box is open (so the
        /// reading pane is the small one) and only when the reading pane has text to bring back.
        /// </summary>
        private void UpdateBringBackVisibility()
        {
            bringBackPanel.Visibility = inputExpanded && document.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShrinkInput_Click(object sender, RoutedEventArgs e) => SetInputExpanded(false);

        private void BringBackLeft_Click(object sender, RoutedEventArgs e) => BringBackToEditBox(document.TakeUnread());

        private void BringBackAll_Click(object sender, RoutedEventArgs e) => BringBackToEditBox(document.TakeAll());

        /// <summary>
        /// Puts text taken out of the reading pane at the top of the edit box, stops any speech (nothing
        /// is left to say from what was taken), and opens the box up for editing.
        /// </summary>
        private void BringBackToEditBox(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }
            reading.Interrupt();

            textbox.Text = textbox.Text == "" ? text : text + "\n" + textbox.Text;
            SetInputExpanded(true);

            // Focusing the box must not trigger the clipboard grab.
            ignoreClipboardGrabUntil = DateTime.UtcNow.AddSeconds(1);
            textbox.Focus();
            textbox.CaretIndex = 0;
        }

        private void Textbox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => SetInputExpanded(true);

        // Clicking in the box while it is small (keyboard focus may already be there) also opens it up.
        private void Textbox_PreviewMouseDown(object sender, MouseButtonEventArgs e) => SetInputExpanded(true);

        // Typing or pasting into a small box that still has focus opens it up again.
        private void Textbox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (textbox.IsKeyboardFocused && textbox.Text != "")
            {
                SetInputExpanded(true);
            }
        }

        private void Textbox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => SetInputExpanded(false);

        private void ReadText(object sender, RoutedEventArgs e)
        {
            if (this.textbox.Text != "")
            {
                string temp = textbox.Text;
                // cut out "read more at"
                if (settings.FormatMarkdown && MarkdownReader.LooksLikeMarkdown(temp))
                {
                    // Headings, lists and code keep their line structure: no flattening of the lines.
                    document.AppendMarkdown(temp, keepSentence: s => !s.ToLower().Contains("read more at"));
                }
                else
                {
                    Filters.CombineLines(ref temp);
                    document.Append(temp, s => !s.ToLower().Contains("read more at"));
                }
                textbox.Text = "";
                SetInputExpanded(false); // the text moved over: back to the small one-line box
            }
            reading.Play();
        }

        /// <summary>Reading is about to speak a sentence: bring the window up if the setting says so.</summary>
        private void OnSentenceStarting()
        {
            if (settings.AutoShowWhilePlaying && WindowState == System.Windows.WindowState.Minimized)
            {
                raise.AppRaised();
                WindowState = System.Windows.WindowState.Normal;
            }
        }

        /// <summary>Reading reached the end: put the window away only if the app raised it and nobody touched it.</summary>
        private readonly System.Windows.Threading.DispatcherTimer autoClearTimer = new();

        /// <summary>A few seconds after reading finishes the text clears, like the Clear button (if still finished by then).</summary>
        private void ScheduleAutoClear()
        {
            autoClearTimer.Stop();
            if (settings.ClearOnNextRequest || !settings.AutoClearAfterReading) return;
            autoClearTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(settings.AutoClearDelaySeconds, 1, 60));
            autoClearTimer.Start();
        }

        private void AutoClearTick(object? sender, EventArgs e)
        {
            autoClearTimer.Stop();
            // New text or a new read in the meantime cancels the clear.
            if (!settings.ClearOnNextRequest && settings.AutoClearAfterReading && !reading.IsPlaying && document.IsAtEnd && reading.PausedAt == null && !reading.ClearHeld) reading.Clear();
        }

        private void OnReadingFinished()
        {
            ScheduleAutoClear();
            if (raise.TakeMinimize())
            {
                if (hiddenBeforeRaise)
                {
                    Hide();   // it was in the tray before the app raised it: back to the tray
                }
                else
                {
                    WindowState = System.Windows.WindowState.Minimized;
                }
                hiddenBeforeRaise = false;
            }
        }

        private void Rewind_Click(object sender, RoutedEventArgs e) => reading.Rewind();

        private void Skip_Click(object sender, RoutedEventArgs e) => reading.Skip();

        private void PlayPause_Click(object sender, RoutedEventArgs e) => PlayOrPause();

        /// <summary>
        /// The one Play/Pause button (and Space): while reading it pauses; otherwise it starts reading,
        /// first adding whatever is in the text box, or resumes from the saved position if the box is empty.
        /// </summary>
        private void PlayOrPause()
        {
            if (reading.IsPlaying)
            {
                reading.Pause();
            }
            else if (textbox.Text != "")
            {
                ReadText(this, new RoutedEventArgs());
            }
            else
            {
                reading.TogglePlayPause();
            }
        }

        private void ClearList(object? sender = null, RoutedEventArgs? e = null) => reading.Clear();

        private bool rawView => settings.ShowRawText;

        private bool HasFormatting() => document.Sentences.Any(s => s.Format != null);

        /// <summary>The popup's raw text button: flips between the laid-out view and the original text with its symbols.</summary>
        private void ToggleRawView()
        {
            settings.ShowRawText = !settings.ShowRawText;   // remembered between runs
            settings.Save();
            __ReadListDisplay__.ShowRaw = settings.ShowRawText;
            RefreshPopup();
        }

        private bool HasPausePoints() => document.Pauses(null, pendingOnly: false).Count > 0;

        /// <summary>The Play all button: read through the marked questions without stopping (and carry on if waiting at one).</summary>
        private void TogglePlayAll()
        {
            reading.PlayAll = !reading.PlayAll;
            if (reading.PlayAll && reading.PausedAt != null)
            {
                reading.Play();
            }
            UpdatePlayAllButton();
            RefreshPopup();
        }

        private void PlayAll_Click(object sender, RoutedEventArgs e) => TogglePlayAll();

        /// <summary>The Play all button shows only while the text has marked questions; it is lit while play-all is on.</summary>
        private void UpdatePlayAllButton()
        {
            bool has = HasPausePoints();
            playAllButton.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            playAllButton.Background = reading.PlayAll && has
                ? (System.Windows.Media.Brush?)TryFindResource("ReadWordBrush") ?? System.Windows.Media.Brushes.Orange
                : System.Windows.SystemColors.ControlBrush;
            playAllLabel.Text = reading.PlayAll && has ? "Play all: on" : "Play all";
            playAllButton.ToolTip = reading.PlayAll
                ? "Play all is on: reading does not pause at marked pauses. Click to pause at each one again."
                : "Pauses at each pause a program marked. Click to read straight through without pausing.";
            popup?.SetPlayAll(has, reading.PlayAll);
            popup?.SetRaw(HasFormatting(), rawView);
        }

        private void SetMainTextSize(double size)
        {
            settings.MainTextSize = Math.Clamp(size, 10, 40);
            settings.Save();
            __ReadListDisplay__.TextSize = settings.MainTextSize;
        }

        /// <summary>Stops speaking. The position is kept, so Pause/Play (or clicking a word) continues from here.</summary>
        private void StopRead(object? sender = null, RoutedEventArgs? e = null) => reading.Pause();

        private void UpdatePauseButton()
        {
            bool playing = reading.IsPlaying;
            pauseGlyph.Text = playing ? "\uE769" : "\uE768";        // pause / play
            pauseGlyph.Foreground = new System.Windows.Media.SolidColorBrush(
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(playing ? "#E0A010" : "#2E9E4F"));
            pauseLabel.Text = playing ? "Pause" : "Play";
        }

        // After a read-selection hotkey brings the window up, don't let the focus change grab (and clear)
        // the clipboard the hotkey just restored.
        DateTime ignoreClipboardGrabUntil = DateTime.MinValue;

        private void Window_GotFocus_1(object sender, RoutedEventArgs e)
        {
            if (DateTime.UtcNow < ignoreClipboardGrabUntil)
            {
                return;
            }
            IDataObject data = Clipboard.GetDataObject();
            if (data.GetDataPresent(DataFormats.Text))
            {
                string clipboardText = (string)data.GetData(DataFormats.Text);
                string? prepared = ClipboardIntake.Prepare(clipboardText, textbox.Text, document, filterSettings);
                if (prepared != null)
                {
                    textbox.Text = textbox.Text + "\n" + prepared;
                    Clipboard.Clear();
                }
            }
        }

        // ---- speaking speed: SAPI scale, -2 (slow) to 10 (fast) ----
        private const int MinRate = -2, MaxRate = 10, RateStep = 1;
        private bool updatingSpeedUi = false;

        private void SetSpeed(int value, bool save = true)
        {
            rate = Math.Clamp(value, MinRate, MaxRate);
            reading.Rate = rate;
            catalog.EngineFor(selectedVoice).SetRate(rate); // GUESS: engines apply it from the next sentence
            if (save)
            {
                settings.Rate = rate;
                settings.Save();
            }
            updatingSpeedUi = true;
            speedText.Text = rate.ToString();
            speedSlider.Value = rate;
            updatingSpeedUi = false;
            speedPopupText.Text = rate.ToString();
            speedButton.ToolTip = $"Speed {rate} (range {MinRate} to {MaxRate})";
        }

        private void SpeedButton_Click(object sender, RoutedEventArgs e) => speedPopup.IsOpen = true;

        private void SpeedMinus_Click(object sender, RoutedEventArgs e) => SetSpeed(rate - RateStep);

        private void SpeedPlus_Click(object sender, RoutedEventArgs e) => SetSpeed(rate + RateStep);

        // ---- reading volume: 0 to 120 percent, reading only (not the system volume) ----
        private const int MinVolume = 0, MaxVolume = 120, VolumeStep = 1;
        private int volume = 100;
        private bool updatingVolumeUi = false;

        private void SetVolume(int value, bool save = true)
        {
            volume = Math.Clamp(value, MinVolume, MaxVolume);
            catalog.SetVolume(volume);
            if (save)
            {
                settings.Volume = volume;
                settings.Save();
            }
            updatingVolumeUi = true;
            volumeText.Text = volume + "%";
            volumeSlider.Value = volume;
            updatingVolumeUi = false;
            volumePopupText.Text = volume + "%";
            volumeButton.ToolTip = $"Reading volume {volume}% (0 to {MaxVolume}%). Above 100% only neural voices get louder; Windows voices stay at 100%.";
        }

        private void VolumeButton_Click(object sender, RoutedEventArgs e) => volumePopup.IsOpen = true;

        // ---- big window: show the - and + beside the speed button; small window: hide them (the slider popup always works) ----
        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var visibility = ResponsiveLayout.ShowSpeedStepButtons(ActualWidth) ? Visibility.Visible : Visibility.Collapsed;
            speedMinus.Visibility = visibility;
            speedPlus.Visibility = visibility;
        }

        // ---- title bar (the window draws its own so that the opacity setting can work) ----
        private void TitleMinimize_Click(object sender, RoutedEventArgs e) => WindowState = System.Windows.WindowState.Minimized;

        private void TitleMaximize_Click(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == System.Windows.WindowState.Maximized ? System.Windows.WindowState.Normal : System.Windows.WindowState.Maximized;

        private void TitleClose_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_StateChanged(object? sender, EventArgs e)
        {
            bool maximized = WindowState == System.Windows.WindowState.Maximized;
            maximizeGlyph.Text = maximized ? "\uE923" : "\uE922";          // restore / maximize
            windowBorder.CornerRadius = new CornerRadius(maximized ? 0 : 8);
            // A borderless window overshoots the screen by its resize border when maximized; pull it back in.
            double overshoot = 8 / VisualTreeHelper.GetDpi(this).DpiScaleX;
            windowBorder.Margin = maximized ? new Thickness(overshoot) : new Thickness(0);
        }

        // ---- settings: opacity and "bring up while playing" ----
        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SettingsWindow(settings, hotkeySettings, ApplyWindowSettings, SetupHotkeys, HotkeyConflicts) { Owner = this };
            dialog.ApiInfo = () => (api?.IsRunning == true, api?.Port ?? 0, api?.Token);
            popupPolicy.KeepForSettings = true;
            previewingPopup = true;
            RefreshPopup();
            try { dialog.ShowDialog(); }
            finally
            {
                popupPolicy.KeepForSettings = false;
                previewingPopup = false;
                popup?.SetPreview(false);
                RefreshPopup();
            }
        }

        private void ResizeHoldElapsed(object? sender, EventArgs e)
        {
            resizeHoldTimer.Stop();
            popupPolicy.KeepForResize = false;
            RefreshPopup();
        }

        private void ApplyWindowSettings()
        {
            reading.GapMs = settings.SentenceGapMs;
            catalog.Neural.ChunkLongSentences = settings.ChunkLongSentences;
            __ReadListDisplay__.TextSize = Math.Clamp(settings.MainTextSize, 10, 40);
            __ReadListDisplay__.ShowRaw = settings.ShowRawText;
            Opacity = Math.Clamp(settings.WindowOpacity, 0.3, 1.0);
            double popup = Math.Clamp(settings.PopupOpacity, 0.3, 1.0);
            if (speedPopup.Child is UIElement speedPanel) speedPanel.Opacity = popup;
            if (volumePopup.Child is UIElement volumePanel) volumePanel.Opacity = popup;
            this.popup?.SetPanelOpacity(popup);
            this.popup?.SetTextSize(settings.PopupTextSize);
            this.popup?.SetMaxSize(settings.PopupMaxWidth, settings.PopupMaxHeight);
            ApplyShellSettings();
        }

        private OcrOptions selectedOCROption => settings.GetOcrOption();

        private bool isCapturing;

        /// <summary>
        /// Takes the screenshot first (before any of our own UI exists), shows it frozen full screen, lets the user drag
        /// a box on it and returns just that part. The main window is never shown, restored or minimized for this.
        /// Returns null if the user cancels. The caller disposes the bitmap.
        /// </summary>
        private System.Drawing.Bitmap? PickFrozenCrop()
        {
            var bounds = ScreenGeometry.VirtualScreenPixels();
            using System.Drawing.Bitmap frozen = Utilities.CaptureScreenInArea(bounds.Location, bounds.Size);
            var crop = RegionSelectWindow.PickFrozen(frozen);
            return crop == null ? null : frozen.Clone(crop.Value, frozen.PixelFormat);
        }

        /// <summary>"Read Region": freeze the screen, let the user drag a box around text, then OCR and read it.</summary>
        private async void ImageRead(object sender, RoutedEventArgs e)
        {
            if (isCapturing)
            {
                return;
            }
            isCapturing = true;
            try
            {
                using var crop = PickFrozenCrop();
                if (crop == null)
                {
                    return;
                }
                await ReadCropAsync(crop);
            }
            finally
            {
                isCapturing = false;
            }
        }

        /// <summary>
        /// Same as Read Region but returns the recognized text instead of reading it (not yet queued).
        /// Returns null if the user cancels or nothing was recognized. Used by other entry points such as hotkeys.
        /// </summary>
        public async Task<string?> SelectRegionAndReadAsync()
        {
            if (isCapturing)
            {
                return null;
            }
            isCapturing = true;
            try
            {
                using var crop = PickFrozenCrop();
                if (crop == null)
                {
                    return null;
                }
                var outcome = await Ocr.OcrEngines.For(selectedOCROption).RecognizeAsync(crop);
                return outcome.Succeeded && !string.IsNullOrWhiteSpace(outcome.Text) ? outcome.Text : null;
            }
            finally
            {
                isCapturing = false;
            }
        }

        private async Task ReadCropAsync(Bitmap crop)
        {
            var outcome = await Ocr.OcrEngines.For(selectedOCROption).RecognizeAsync(crop);
            if (!outcome.Succeeded || string.IsNullOrWhiteSpace(outcome.Text))
            {
                string message = outcome.ErrorMessage ?? "No text found in that region. Try a bigger box, or switch the OCR engine.";
                textbox.Text = message;
                statusText.Text = message;
                return;
            }

            // A sentence cut off at the bottom of the last capture continues at the top of this one.
            // GUESS: only joins when we are on or past the last sentence, as the old savedEnd did.
            string readText = OcrTextProcessor.Process(outcome.Text, document.TakeIncompleteTail(), filterSettings);

            textbox.Text = readText;

            this.ReadText(this, new RoutedEventArgs());
        }

        /// <summary>
        /// Keyboard shortcuts. Handled in the preview (tunnelling) event so a focused button
        /// does not also "click" on Space while reading has the keyboard. When the user has Tabbed to a button, slider
        /// or drop-down, that control keeps Space and the arrows (so Stop and Skip work from the keyboard); a mouse click
        /// puts the keyboard back with reading (Space plays or pauses again) until the next Tab.
        ///   Space                  play / pause (unless typing in the text box)
        ///   Ctrl+Space             play / pause, even while typing
        ///   Left / Right           rewind / skip (unless typing in the text box)
        ///   Ctrl+Left / Ctrl+Right rewind / skip, even while typing
        /// </summary>
        private bool keyboardNavigating;

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            raise.UserInteracted();
            if (e.Key == Key.Tab) keyboardNavigating = true;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            // Escape stops reading, but never while typing or while a drop-down is using it to close.
            if (e.Key == Key.Escape && !ctrl && Keyboard.FocusedElement is not (TextBox or ComboBox or ComboBoxItem))
            {
                StopRead();
                e.Handled = true;
                return;
            }
            // Typing in the text box, or working a focused button, slider or drop-down: Space and the arrows belong to that control
            // (Space presses the focused button, so Stop and Skip work from the keyboard). Ctrl+Space and Ctrl+arrows still reach reading.
            bool typing = !ctrl && (Keyboard.FocusedElement is TextBox
                || (keyboardNavigating && Keyboard.FocusedElement is System.Windows.Controls.Primitives.ButtonBase or Slider or ComboBox));
            if (typing)
            {
                return;
            }

            switch (e.Key)
            {
                case Key.Space:
                    PlayOrPause();
                    e.Handled = true;
                    break;
                case Key.Left:
                    reading.Rewind();
                    e.Handled = true;
                    break;
                case Key.Right:
                    reading.Skip();
                    e.Handled = true;
                    break;
            }
        }
    }
}
