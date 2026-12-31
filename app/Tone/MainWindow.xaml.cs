using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Tone.Controls;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Services;
using Tone.Shell;
using Tone.Views;

namespace Tone;

public sealed partial class MainWindow : Window
{
    private readonly ObservableCollection<OutputItem> _outputs = [];
    private bool _syncingOutputs;
    private bool _engineConfigured;

    public MainWindow()
    {
        InitializeComponent();
        SystemBackdrop = new TintedMicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Tone.ico"));
        AppWindow.Closing += OnClosing;
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op)
        {
            op.IsAlwaysOnTop = Settings.Current.AlwaysOnTop;
        }

        OutputsList.ItemsSource = _outputs;
        // Even margins: the space under the shell matches the space above it, title bar included.
        AppTitleBar.SizeChanged += (_, _) =>
        {
            ShellLayout.SetBottomInset(AppTitleBar.ActualHeight);
            PlaceNotice();
        };
        SwitchNotice.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => PlaceNotice());
        ShellLayout.DetailsToggled += PlaceNotice;
        OutputState.DevicesChanged += SyncOutputs;
        OutputState.SelectionChanged += SyncSelection;

        EngineBar.Message = "Starting audio engine…";
        EngineBar.Severity = InfoBarSeverity.Informational;
        EngineBar.IsOpen = true;
        PowerItem.IsEnabled = false;

        // a narrow window folds the outputs to icons; the button still opens them
        Root.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < NarrowWidth;
            if (narrow != _narrow)
            {
                _narrow = narrow;
                ShowSources(!narrow);
            }
        };
        Activated += (_, e) => IsActive = e.WindowActivationState != WindowActivationState.Deactivated;
        OutputState.DevicesChanged += ShowSwitch;
        _switchTimer = DispatcherQueue.CreateTimer();
        _switchTimer.Interval = TimeSpan.FromSeconds(10);
        _switchTimer.IsRepeating = false;
        _switchTimer.Tick += (_, _) => SwitchNotice.Visibility = Visibility.Collapsed;
        try
        {
            Live.Start(DispatcherQueue);
        }
        catch (Exception ex)
        {
            Log.Error("Start effect settings", ex);
        }

        if (App.Demo)
        {
            EngineBar.IsOpen = false;
            PowerItem.IsEnabled = true;
            PowerItem.IsChecked = true;
        }

        ShowEffects();
        // the mouse's back button leaves Settings, as Back and Esc do
        Root.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
        {
            if (ContentFrame.Content is SettingsPage && e.GetCurrentPoint(Root).Properties.IsXButton1Pressed)
            {
                ShowEffects();
                e.Handled = true;
            }
        }), true);
    }

    public bool IsActive { get; private set; }

    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _switchTimer;
    private DateTime? _shownSwitch;
    private Action? _undo;

    /// <summary>What just happened, above power and Settings, with Undo when it can be undone.</summary>
    public void Notice(string text, Action? undo = null)
    {
        _undo = undo;
        SwitchText.Text = text;
        UndoButton.Visibility = undo == null ? Visibility.Collapsed : Visibility.Visible;
        SwitchNotice.Visibility = Visibility.Visible;
        _switchTimer.Stop();
        _switchTimer.Start();
    }

    private void ShowSwitch()
    {
        if (OutputState.LastSwitch == _shownSwitch || OutputState.Active is not { } now)
        {
            return;
        }
        _shownSwitch = OutputState.LastSwitch;
        var previous = OutputState.PreviousActiveId;
        if (previous == null || OutputState.Outputs.All(o => o.Id != previous))
        {
            SwitchNotice.Visibility = Visibility.Collapsed;
            return;
        }
        Notice($"Switched to {OutputState.ShortName(now)}", () => OutputState.Play(previous));
        // the bar is only seen while Tone is in front
        if (!App.Demo && (!IsActive || !AppWindow.IsVisible))
        {
            Notify.Show("Output changed", SwitchText.Text);
        }
    }

    private void OnUndoSwitch(object sender, RoutedEventArgs e)
    {
        SwitchNotice.Visibility = Visibility.Collapsed;
        _undo?.Invoke();
    }

    private static readonly TimeSpan EngineTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Starts the native engine off the UI thread so a slow or stuck start cannot freeze the window.</summary>
    public void StartEngine(bool skip)
    {
        if (skip)
        {
            Log.Info("--no-engine given: engine start skipped");
            ToneEngine.MarkSkipped("The engine was disabled with --no-engine.");
            OnEngineStateChanged();
            return;
        }

        if (!DriverSetup.IsDeviceInstalled())
        {
            Log.Info("FxSound Audio Enhancer device not found");
            ToneEngine.MarkFailed("The Tone audio driver is not installed.");
            ShowDriverMissing();
            return;
        }

        if (FxSoundGuard.IsRunning())
        {
            Log.Info("FxSound is running; waiting before starting the engine");
            ShowFxSoundRunning();
            return;
        }

        Log.Info("Engine init starting");
        var watch = Stopwatch.StartNew();
        var init = Task.Run(() =>
        {
            ToneEngine.Initialize();
            return 0;
        });

        _ = Task.Run(async () =>
        {
            bool finished = await Task.WhenAny(init, Task.Delay(EngineTimeout)) == init;
            if (finished && init.IsFaulted)
            {
                Log.Error("Engine init", init.Exception!.GetBaseException());
                ToneEngine.MarkFailed("The engine failed to start: " + init.Exception.GetBaseException().Message);
            }
            else if (!finished)
            {
                Log.Info($"Engine init timed out after {watch.ElapsedMilliseconds} ms");
                ToneEngine.MarkFailed("Audio engine did not start (timed out).");
            }
            else
            {
                Log.Info($"Engine init finished in {watch.ElapsedMilliseconds} ms: available={ToneEngine.IsAvailable}, reason={ToneEngine.UnavailableReason}");
            }
            if (!DispatcherQueue.TryEnqueue(OnEngineStateChanged))
            {
                Log.Info("Could not marshal engine state to the UI thread");
            }
        });
    }

    private void ShowDriverMissing()
    {
        EngineBar.Title = "Audio driver not installed";
        EngineBar.Message = "Tone needs its virtual audio device to process sound.";
        EngineBar.Severity = InfoBarSeverity.Warning;
        var button = new Button { Content = "Install audio driver", Style = ToneStyles.GetButton("TonePrimaryButton") };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            EngineBar.Message = "Installing… approve the Windows prompt.";
            bool ok = await DriverSetup.InstallAsync();
            if (ok && DriverSetup.IsDeviceInstalled())
            {
                EngineBar.ActionButton = null;
                StartEngine(false);
            }
            else
            {
                button.IsEnabled = true;
                EngineBar.Message = "The driver was not installed. See %ProgramData%\\Tone\\driver-install.log.";
            }
        };
        EngineBar.ActionButton = button;
        EngineBar.IsOpen = true;
        PowerItem.IsEnabled = false;
    }

    private void ShowFxSoundRunning()
    {
        EngineBar.Title = "FxSound is running";
        EngineBar.Message = "Tone and FxSound share the audio driver; only one can run at a time.";
        EngineBar.Severity = InfoBarSeverity.Warning;
        var button = new Button { Content = "Close FxSound", Style = ToneStyles.GetButton("TonePrimaryButton") };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            await FxSoundGuard.CloseAsync();
            EngineBar.ActionButton = null;
            EngineBar.Title = "Audio engine unavailable";
            StartEngine(false);
        };
        EngineBar.ActionButton = button;
        EngineBar.IsOpen = true;
        PowerItem.IsEnabled = false;
    }

    /// <summary>Updates the InfoBar and power toggle, and asks the current page to refresh.</summary>
    public void OnEngineStateChanged()
    {
        try
        {
            if (ToneEngine.IsAvailable)
            {
                EngineBar.IsOpen = false;
                PowerItem.IsEnabled = true;
                if (!_engineConfigured)
                {
                    _engineConfigured = true;
                    StartProcessing();
                    OutputState.Start(DispatcherQueue);
                    SessionHost.Start(Settings.Current.Power, DispatcherQueue);
                    if (SessionHost.Session is { } session)
                    {
                        session.DoseReminder += percent => DispatcherQueue.TryEnqueue(() => RemindDose(percent));
                    }
                    else
                    {
                        ShowBar("Effects are not running", "The effect engine could not be started. See tone.log.", InfoBarSeverity.Warning, null);
                    }
                    PowerChanged += () => SessionHost.Session?.SetPower(Settings.Current.Power);
                    LocalApi.Start(DispatcherQueue);
                    SyncOutputs();
                    EngineStarted?.Invoke();
                }
            }
            else if (EngineBar.ActionButton == null)
            {
                EngineBar.Title = "Audio engine unavailable";
                EngineBar.Message = ToneEngine.UnavailableReason;
                EngineBar.Severity = InfoBarSeverity.Warning;
                EngineBar.IsOpen = true;
                PowerItem.IsEnabled = false;
            }
            (ContentFrame.Content as IEngineAware)?.Refresh();
        }
        catch (Exception ex)
        {
            Log.Error("OnEngineStateChanged", ex);
        }
    }

    /// <summary>A Windows notification, or the bar in the window when notifications are off.</summary>
    private void RemindDose(int percent)
    {
        const string title = "Listening reminder";
        var message = $"About {percent}% of the weekly sound allowance used (estimate).";
        if (!Notify.Show(title, message))
        {
            ShowBar(title, message, InfoBarSeverity.Warning, null);
        }
    }

    private Tray? _tray;
    private bool _exiting;

    /// <summary>Called once after the window is created: tray icon, hotkeys, update check.</summary>
    public void InitializeShell()
    {
        try
        {
            _tray = new Tray(this);
        }
        catch (Exception ex)
        {
            Log.Error("Tray", ex);
        }
        try
        {
            Hotkeys.Attach(WinRT.Interop.WindowNative.GetWindowHandle(this));
            RegisterHotkeys();
        }
        catch (Exception ex)
        {
            Log.Error("Hotkeys", ex);
        }
        if (Settings.Current.AutoUpdate)
        {
            _ = CheckForUpdatesAsync(false);
        }
    }

    public List<string> RegisterHotkeys()
    {
        if (!Settings.Current.HotkeysEnabled)
        {
            return Hotkeys.Register([]);
        }
        var h = Settings.Current.Hotkeys;
        return Hotkeys.Register(
        [
            (h.TogglePower, () => SetPower(!Settings.Current.Power)),
            (h.NextOutput, OutputState.NextOutput),
            (h.NextMode, Presets.Next),
            (h.OpenTone, ShowFromTray),
        ]);
    }

    public async Task CheckForUpdatesAsync(bool userAsked)
    {
        var info = await Updater.CheckAsync();
        if (info == null)
        {
            if (userAsked && Updater.CheckError is { } error)
            {
                ShowBar("Could not check for updates", error, InfoBarSeverity.Warning, null);
            }
            else if (userAsked)
            {
                ShowBar("Tone is up to date", $"Version {Updater.DisplayVersion}.", InfoBarSeverity.Success, null);
            }
            return;
        }
        var button = Ui.Primary("Update now");
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            EngineBar.Message = "Downloading…";
            if (await Updater.InstallAsync(info, new Progress<double>(v => EngineBar.Message = $"Downloading… {v:P0}")))
            {
                ExitApp();
            }
            else
            {
                button.IsEnabled = true;
                EngineBar.Message = "The update could not be installed. See tone.log.";
            }
        };
        ShowBar($"Tone {info.Version} is available", "Update now to get the latest fixes.", InfoBarSeverity.Informational, button);
    }

    private void ShowBar(string title, string message, InfoBarSeverity severity, ButtonBase? action)
    {
        EngineBar.Title = title;
        EngineBar.Message = message;
        EngineBar.Severity = severity;
        EngineBar.ActionButton = action;
        EngineBar.IsOpen = true;
    }

    public void ShowFromTray()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p && p.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized)
        {
            p.Restore();
        }
        Activate();
    }

    public void ShowMini() => _tray?.ShowMini();

    private void OnClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (!_exiting && Settings.Current.CloseToTray && _tray != null)
        {
            args.Cancel = true;
            AppWindow.Hide();
        }
    }

    /// <summary>Really quits: hands the default device back to the real output and shuts the engine down.</summary>
    public void ExitApp()
    {
        _exiting = true;
        _tray?.Dispose();
        Close();
        Application.Current.Exit();
    }

    /// <summary>Raised once the engine is running and outputs are known (tray, hotkeys hook in here).</summary>
    public event Action? EngineStarted;

    // Like FxSound on launch: turn processing on (if it was on last time) and route to the preferred
    // output, which makes the virtual device the Windows default so system audio flows through the engine.
    private void StartProcessing()
    {
        try
        {
            bool on = Settings.Current.Power;
            ToneEngine.SetPower(on);
            PowerItem.IsChecked = on;
            ToneEngine.SetPrioritizeNewDevices(Settings.Current.PrioritizeNew);
            ToneEngine.SelectPreferredOutput();
            Log.Info($"Processing {(on ? "on" : "off")}, preferred output selected");
        }
        catch (Exception ex) when (ex is ToneEngineException or DllNotFoundException)
        {
            Log.Error("Start processing", ex);
        }
    }

    public void SetPower(bool on)
    {
        _settingPower = true;
        try
        {
            ToneEngine.SetPower(on);
            if (on)
            {
                ToneEngine.SelectPreferredOutput();
            }
            Settings.Current.Power = on;
            Settings.Save();
            PowerItem.IsChecked = on;
            PowerChanged?.Invoke();
        }
        catch (Exception ex) when (ex is ToneEngineException or DllNotFoundException)
        {
            Log.Error("Set power", ex);
            PowerItem.IsChecked = !on;
            EngineBar.Message = ex.Message;
            EngineBar.IsOpen = true;
        }
        finally
        {
            _settingPower = false;
        }
    }

    public event Action? PowerChanged;

    // Checked as well as Click: screen readers toggle without clicking. Setting it from code changes nothing here.
    private void OnPowerClick(object sender, RoutedEventArgs e)
    {
        bool on = PowerItem.IsChecked == true;
        if (!_settingPower && on != Settings.Current.Power)
        {
            SetPower(on);
        }
    }

    private bool _settingPower;

    private void OnSettingsClick(object sender, RoutedEventArgs e) => ShowSettings();

    public object? PageContent => ContentFrame.Content;

    /// <summary>Effects is the only page; Settings opens in its place and Back returns.</summary>
    public void ShowEffects() => Navigate(typeof(EffectsPage));

    public SettingsPage? ShowSettings()
    {
        Navigate(typeof(SettingsPage));
        return ContentFrame.Content as SettingsPage;
    }

    private void Navigate(Type page)
    {
        if (ContentFrame.CurrentSourcePageType != page)
        {
            ContentFrame.Navigate(page);
        }
    }

    // Outputs column

    private void SyncOutputs()
    {
        _syncingOutputs = true;
        try
        {
            var ids = OutputState.Outputs.Select(o => o.Id).ToList();
            if (!ids.SequenceEqual(_outputs.Select(o => o.Id)))
            {
                // Move or insert in place so the list animates instead of rebuilding.
                for (int i = 0; i < ids.Count; i++)
                {
                    int at = -1;
                    for (int j = i; j < _outputs.Count; j++)
                    {
                        if (_outputs[j].Id == ids[i])
                        {
                            at = j;
                            break;
                        }
                    }
                    if (at < 0)
                    {
                        _outputs.Insert(i, new OutputItem(ids[i]));
                    }
                    else if (at != i)
                    {
                        _outputs.Move(at, i);
                    }
                }
                while (_outputs.Count > ids.Count)
                {
                    _outputs.RemoveAt(_outputs.Count - 1);
                }
            }
        }
        finally
        {
            _syncingOutputs = false;
        }
        SyncSelection();
        RenderInputs();
        if (SourcesStrip.Visibility == Visibility.Visible)
        {
            RenderStrip();
        }
    }

    private void SyncSelection()
    {
        _syncingOutputs = true;
        OutputsList.SelectedItem = _outputs.FirstOrDefault(o => o.Id == OutputState.SelectedId);
        _syncingOutputs = false;
    }

    private void OnOutputSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncingOutputs && OutputsList.SelectedItem is OutputItem item)
        {
            OutputState.Select(item.Id);
        }
    }

    private void OnOutputDragStarting(object sender, DragItemsStartingEventArgs e)
    {
        OutputState.Paused = true;
        DragHint.Visibility = Visibility.Visible;
    }

    private const double NarrowWidth = 1250;
    private bool _narrow;

    private void OnToggleSources(object sender, RoutedEventArgs e) => ShowSources(SourcesPane.Visibility != Visibility.Visible);

    private void ShowSources(bool show)
    {
        SourcesPane.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SourcesStrip.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Footer.Orientation = show ? Orientation.Horizontal : Orientation.Vertical;
        Footer.Margin = new Thickness(show ? 14 : 12, 0, show ? 0 : 12, 12);
        PlaceNotice();
        if (!show)
        {
            RenderStrip();
        }
    }

    /// <summary>
    /// The notice sits above the footer of the Outputs column. Folded, the column is too narrow for it: it goes to the
    /// bottom centre of the main shell, and the page makes room so it covers nothing.
    /// </summary>
    private void PlaceNotice()
    {
        var folded = SourcesStrip.Visibility == Visibility.Visible;
        Grid.SetColumn(SwitchNotice, folded ? 1 : 0);
        Grid.SetColumnSpan(SwitchNotice, folded ? 1 : 2);
        SwitchNotice.HorizontalAlignment = folded ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        // the shell ends 8 px from the window, or before the 280 px details column and its gap
        SwitchNotice.Margin = folded
            ? new Thickness(0, 0, ShellLayout.DetailsCollapsed ? 8 : 296, ShellLayout.BottomInset + 16)
            : new Thickness(14, 0, 0, 56);
        ShellLayout.SetNoticeSpace(folded && SwitchNotice.Visibility == Visibility.Visible ? 64 : 0);
    }

    private void RenderStrip()
    {
        StripIcons.Children.Clear();
        foreach (var d in OutputState.Outputs)
        {
            var b = new Button
            {
                Width = Ui.ControlHeight,
                Height = Ui.ControlHeight,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(Ui.ControlHeight / 2),
                Background = ToneBrushes.Get("ToneRaisedBrush"),
                BorderBrush = ToneBrushes.Get(d.IsOutput ? "ToneAccentBrush" : d.Id == OutputState.SelectedId ? "ToneSelectedBorderBrush" : "ToneStrongBorderBrush"),
                BorderThickness = new Thickness(2),
                Opacity = OutputState.IsDisabled(d) ? 0.5 : 1,
                Content = new FontIcon { Glyph = OutputState.Glyph(d), FontSize = 14, Foreground = ToneBrushes.Get("ToneTextBrush") },
            };
            ToolTipService.SetToolTip(b, d.Name);
            string id = d.Id;
            b.Click += (_, _) => OutputState.Select(id);
            StripIcons.Children.Add(b);
        }
    }

    private void RenderInputs()
    {
        InputsPanel.Children.Clear();
        var inputs = OutputState.Inputs;
        InputsHeader.Visibility = inputs.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var e in inputs)
        {
            var toggle = new ToneToggle { IsOn = e.Enabled, VerticalAlignment = VerticalAlignment.Center };
            ToolTipService.SetToolTip(toggle, "On: enabled in Windows. Off: disabled in Windows.");
            string id = e.Id;
            toggle.Toggled += (_, _) => OutputState.SetEnabled(id, toggle.IsOn);
            var icon = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(16),
                Background = ToneBrushes.Get("ToneRaisedBrush"),
                BorderBrush = ToneBrushes.Get("ToneStrongBorderBrush"),
                BorderThickness = new Thickness(1),
                Child = new FontIcon { Glyph = "\uE720", FontSize = 14, Foreground = ToneBrushes.Get("ToneTextBrush") },
            };
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Ui.Text(e.Name, "ToneBodyText"), Ui.Label(e.Adapter) } };
            ((TextBlock)names.Children[0]).Foreground = ToneBrushes.Get("ToneTextBrush");
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(icon);
            Grid.SetColumn(names, 1);
            row.Children.Add(names);
            Grid.SetColumn(toggle, 2);
            row.Children.Add(toggle);
            var card = Ui.Card(row, 10);
            card.Opacity = e.Enabled ? 1 : 0.5;
            InputsPanel.Children.Add(card);
        }
    }

    private void OnOutputDragCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        DragHint.Visibility = Visibility.Collapsed;
        OutputState.Paused = false;
        var order = _outputs.Select(o => o.Id).ToList();
        if (!order.SequenceEqual(OutputState.Outputs.Select(o => o.Id)))
        {
            OutputState.Reorder(order);
            // Top plays first: re-pick the output after a reorder.
            if (Settings.Current.Power)
            {
                try
                {
                    ToneEngine.SelectPreferredOutput();
                }
                catch (ToneEngineException ex)
                {
                    Log.Failure("Select output after reorder", ex);
                }
                OutputState.Refresh();
            }
        }
    }
}
