using System.Diagnostics;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Grid = Microsoft.UI.Xaml.Controls.Grid;
using Tone.Controls;
using Tone.Core;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Services;

namespace Tone.Views;

/// <summary>App-wide settings, grouped, with a jump list in the right column. Diagnostics is the last group.</summary>
public sealed partial class SettingsPage : Page, IEngineAware
{
    private readonly StackPanel _main = new() { Spacing = 6, Padding = new Thickness(0, 0, 12, 24) };
    private readonly ScrollViewer _scroll;
    private readonly Dictionary<string, FrameworkElement> _anchors = [];
    private readonly TextBlock _hotkeyStatus = Ui.Label("");
    private DiagnosticsSection? _diagnostics;

    public SettingsPage()
    {
        InitializeComponent();
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _main };
        Shell.Qualifier = "App";
        Shell.MainContent = _scroll;
        Shell.HeaderControls = Ui.Secondary("Back", (_, _) => App.Main?.ShowEffects());
        var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, e) =>
        {
            e.Handled = true;
            App.Main?.ShowEffects();
        };
        KeyboardAccelerators.Add(escape);
        KeyboardAcceleratorPlacementMode = Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;
        Build();
    }

    /// <summary>Opens every part of Diagnostics and scrolls to it.</summary>
    public void ShowDiagnostics()
    {
        _diagnostics?.Expand();
        void Scroll() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            _anchors["Diagnostics"].StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false }));
        if (IsLoaded)
        {
            Scroll();
        }
        else
        {
            Loaded += (_, _) => Scroll();
        }
    }

    private readonly StackPanel _outputs = new() { Spacing = 6 };

    public void Refresh() => BuildOutputs();

    private void BuildOutputs()
    {
        _outputs.Children.Clear();
        if (SessionHost.Store is not { } store)
        {
            return;
        }
        foreach (var d in OutputState.AllDevices)
        {
            var route = Live.RouteOf(d);
            var choice = Ui.Select(["Automatic", "Headphones", "Speaker"],
                store.ClassOverride(route.Key) switch { DeviceClass.Headphones => 1, DeviceClass.Speaker => 2, _ => 0 }, 140);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(choice, $"{d.Name} is");
            choice.SelectionChanged += (_, _) => store.SetClassOverride(route.Key,
                choice.SelectedIndex switch { 1 => DeviceClass.Headphones, 2 => DeviceClass.Speaker, _ => null });
            var forget = Ui.Secondary("Forget", (_, _) =>
            {
                store.Forget(route.Key);
                Live.Repo.SaveHearing(route.Key, null);
                if (!d.IsConnected)
                {
                    OutputState.Forget(d.Id);
                }
                BuildOutputs();
            });
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(forget, $"Forget {d.Name}");
            var state = $"{(d.IsConnected ? "Connected" : "Not connected")} · {(store.Linked(route.Key) ? "Global settings" : "Own settings")}";
            _outputs.Children.Add(new SettingsCard
            {
                Header = d.Name,
                Description = state,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { choice, forget } },
            });
        }
    }

    private static AppSettings S => Settings.Current;

    private void Group(string title)
    {
        var t = Ui.Title(title);
        t.Margin = new Thickness(0, _anchors.Count == 0 ? 0 : 22, 0, 6);
        _anchors[title] = t;
        _main.Children.Add(t);
    }

    private void Card(string header, string? description, FrameworkElement content)
    {
        // a SettingsCard does not hand its header to the control inside it
        if (content is ToneToggle or TextBox)
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(content, header);
        }
        _main.Children.Add(new SettingsCard { Header = header, Description = description, Content = content });
    }

    private ToneToggle Toggle(bool value, Action<bool> set)
    {
        var t = new ToneToggle { IsOn = value };
        t.Toggled += (_, _) =>
        {
            set(t.IsOn);
            Settings.Save();
        };
        return t;
    }

    private void Build()
    {
        Group("General");
        Card("Start with Windows", "Starts in the tray.", Toggle(Startup.IsEnabled, Startup.Set));

        Card("Start minimized", "Open to the tray instead of the window.", Toggle(S.StartMinimized, v => S.StartMinimized = v));
        Card("Close to the tray", "The close button keeps Tone running.", Toggle(S.CloseToTray, v => S.CloseToTray = v));
        Card("Always on top", null, Toggle(S.AlwaysOnTop, v =>
        {
            S.AlwaysOnTop = v;
            if (App.Main?.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p)
            {
                p.IsAlwaysOnTop = v;
            }
        }));
        Card("Notifications", "A Windows notification when the output changes while Tone is not in front, and the listening reminder.", Toggle(S.Notifications, v => S.Notifications = v));
        var mini = Ui.Secondary("Open", (_, _) => App.Main?.ShowMini());
        Card("Mini window", "A small always-on-top window with the quick controls.", mini);

        Group("Saved outputs");
        _main.Children.Add(_outputs);
        BuildOutputs();

        Group("Graph and visualizer");
        _main.Children.Add(Ui.Card(GraphOptions.Build(360)));
        _main.Children.Add(Ui.Card(VisualizerCard()));

        Group("Devices and failover");
        Card("Switch to next output on disconnect", "When the playing output goes away, the next one in the Outputs column takes over.", Toggle(S.Failover, v => S.Failover = v));
        Card("Prioritize new devices", "Newly connected outputs go to the top of the list.", Toggle(S.PrioritizeNew, v =>
        {
            S.PrioritizeNew = v;
            Try(() => ToneEngine.SetPrioritizeNewDevices(v));
        }));
        Group("Keyboard shortcuts");
        Card("Global shortcuts", "Work from any app.", Toggle(S.HotkeysEnabled, v =>
        {
            S.HotkeysEnabled = v;
            ApplyHotkeys();
        }));
        HotkeyCard("Processing on or off", () => S.Hotkeys.TogglePower, v => S.Hotkeys.TogglePower = v);
        HotkeyCard("Next output", () => S.Hotkeys.NextOutput, v => S.Hotkeys.NextOutput = v);
        HotkeyCard("Next preset", () => S.Hotkeys.NextMode, v => S.Hotkeys.NextMode = v);
        HotkeyCard("Open Tone", () => S.Hotkeys.OpenTone, v => S.Hotkeys.OpenTone = v);
        _main.Children.Add(_hotkeyStatus);

        Group("Audio engine");
        bool driver = DriverSetup.IsDeviceInstalled();
        var reinstall = Ui.Secondary(driver ? "Reinstall" : "Install", async (s, _) =>
        {
            ((Button)s).IsEnabled = false;
            bool ok = await DriverSetup.InstallAsync();
            ((Button)s).Content = ok ? "Installed" : "Failed";
        });
        Card("Audio driver", driver ? "FxSound Audio Enhancer virtual device is installed." : "Not installed: Tone can't process sound.", reinstall);
        var widgetButton = Ui.Secondary("Install or repair", async (s, _) =>
        {
            var b = (Button)s;
            b.IsEnabled = false;
            b.Content = "Installing\u2026";
            bool ok = await WidgetSetup.InstallAsync();
            b.Content = ok && await Task.Run(WidgetSetup.IsInstalled) ? "Installed" : "Failed: see widget-install.log";
            b.IsEnabled = true;
        });
        widgetButton.IsEnabled = WidgetSetup.IsAvailable;
        Card("Xbox Game Bar widget", WidgetSetup.IsAvailable ? "Adds Tone to Game Bar (Win+G). Log: %ProgramData%\\Tone\\widget-install.log" : "Not included in this build.", widgetButton);
        Card("Engine", ToneEngine.IsAvailable ? "Running." : ToneEngine.UnavailableReason, Ui.Value(ToneEngine.IsAvailable ? "On" : "Off"));
        var logs = Ui.Secondary("Open folder", (_, _) => Open(Settings.Folder));
        Card("Logs", "tone.log and settings live in %LOCALAPPDATA%\\Tone.", logs);
        var presetsFolder = Ui.Secondary("Open folder", (_, _) =>
        {
            Directory.CreateDirectory(Presets.UserDir);
            Open(Presets.UserDir);
        });
        Card("Presets folder", null, presetsFolder);

        Group("Updates");
        Card("Update automatically", "Checks GitHub for a new release when Tone starts.", Toggle(S.AutoUpdate, v => S.AutoUpdate = v));
        var check = Ui.Secondary("Check now", async (_, _) =>
        {
            if (App.Main != null)
            {
                await App.Main.CheckForUpdatesAsync(true);
            }
        });
        Card("Version", $"Tone {Updater.DisplayVersion} · {(Updater.IsInstalled ? "installed" : "portable")}", check);

        Group("About and support");
        Card("Source code", "github.com/Ferosnow95/Tone-desktop", Ui.Secondary("Open", (_, _) => Open("https://github.com/Ferosnow95/Tone-desktop")));
        Card("Report a problem", "Opens a new issue. Attach tone.log if you can.", Ui.Secondary("Open", (_, _) => Open("https://github.com/Ferosnow95/Tone-desktop/issues/new")));
        Card("Changelog", null, Ui.Secondary("Open", (_, _) => Open("https://github.com/Ferosnow95/Tone-desktop/releases")));
        Card("Licences", "Tone is AGPL-3.0; the audio engine and its parts keep their own licences.", Ui.Secondary("Show", (_, _) => Licences()));

        Group("Diagnostics");
        _diagnostics = new DiagnosticsSection();
        _main.Children.Add(_diagnostics.Panel);

        // Right column: jump list and resets.
        var jump = new StackPanel { Spacing = 4, Padding = new Thickness(6, 18, 4, 4) };
        jump.Children.Add(Ui.Label("Jump to"));
        foreach (var (name, anchor) in _anchors)
        {
            var b = new HyperlinkButton { Content = name, Padding = new Thickness(0, 4, 0, 4), Foreground = ToneBrushes.Get("ToneTextSecondaryBrush") };
            b.Click += (_, _) => anchor.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = true });
            jump.Children.Add(b);
        }
        jump.Children.Add(new Border { Height = 18 });
        var resetEq = Ui.Secondary("Reset effect settings", (_, _) => SessionHost.Store?.Reset());
        resetEq.HorizontalAlignment = HorizontalAlignment.Stretch;
        jump.Children.Add(resetEq);
        var resetAll = Ui.Destructive("Reset all settings", async (_, _) =>
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Reset all settings?",
                Content = "Effect chains, shortcuts and options go back to their defaults. This can't be undone.",
                PrimaryButtonText = "Reset",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await Pickers.Show(dialog) == ContentDialogResult.Primary)
            {
                Settings.Reset();
                SessionHost.Store?.Reset();
                Frame.Navigate(typeof(SettingsPage));
            }
        });
        resetAll.Margin = new Thickness(0, 8, 0, 0);
        jump.Children.Add(resetAll);
        Shell.DetailsContent = jump;
    }

    /// <summary>The visualizer's options with its preview beside them, or under them when there is no room.</summary>
    private Grid VisualizerCard()
    {
        var f = new Form();
        var preview = new Visualizer { Height = 220, Visibility = S.Visualizer ? Visibility.Visible : Visibility.Collapsed };
        f.Switch("Visualizer preview", S.Visualizer, on =>
        {
            S.Visualizer = on;
            Settings.Save();
            preview.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        });
        GraphOptions.Visualizer(f);
        f.Panel.MaxWidth = 360;
        f.Panel.HorizontalAlignment = HorizontalAlignment.Stretch;
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(f.Panel);
        Grid.SetColumn(preview, 1);
        grid.Children.Add(preview);
        grid.SizeChanged += (_, e) =>
        {
            var under = e.NewSize.Width < 520;
            Grid.SetColumn(preview, under ? 0 : 1);
            Grid.SetRow(preview, under ? 1 : 0);
            Grid.SetColumnSpan(f.Panel, under ? 2 : 1);
            Grid.SetColumnSpan(preview, under ? 2 : 1);
        };
        return grid;
    }

    /// <summary>Every licence file shipped with the app.</summary>
    public static async void Licences()
    {
        var list = new StackPanel { Spacing = 4 };
        var roots = new[] { Path.Combine(AppContext.BaseDirectory, "Licenses"), Path.Combine(AppContext.BaseDirectory, "Assets", "Sound") };
        var notices = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md");
        foreach (var file in roots.Where(Directory.Exists).SelectMany(r => Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories))
                     .Where(f => new[] { "LICENSE", "LICENCE", "COPYING", "NOTICE" }.Any(n => Path.GetFileName(f).Contains(n, StringComparison.OrdinalIgnoreCase)))
                     .Concat(new[] { notices }.Where(File.Exists)))
        {
            var text = new TextBlock { Style = ToneStyles.Get("ToneLabelText"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            var section = new Expander { Header = Path.GetRelativePath(AppContext.BaseDirectory, file), Content = text, HorizontalAlignment = HorizontalAlignment.Stretch };
            section.Expanding += (_, _) =>
            {
                if (text.Text.Length == 0)
                {
                    text.Text = File.ReadAllText(file);
                }
            };
            list.Children.Add(section);
        }
        if (list.Children.Count == 0)
        {
            list.Children.Add(Ui.Label("No licence files in this build."));
        }
        await Pickers.Show(Pickers.Dialog("Licences", new ScrollViewer { Width = 460, Height = 420, Content = list }));
    }

    private void HotkeyCard(string header, Func<string> get, Action<string> set)
    {
        var box = new TextBox { Text = get(), Width = 170, Height = Ui.ControlHeight };
        box.LostFocus += (_, _) =>
        {
            if (box.Text != get())
            {
                if (!Hotkeys.TryParse(box.Text, out _, out _))
                {
                    _hotkeyStatus.Text = $"\"{box.Text}\" isn't a valid shortcut. Use a form like Ctrl+Alt+P.";
                    box.Text = get();
                    return;
                }
                set(box.Text);
                ApplyHotkeys();
            }
        };
        Card(header, null, box);
    }

    private void ApplyHotkeys()
    {
        Settings.Save();
        var failed = App.Main?.RegisterHotkeys() ?? [];
        _hotkeyStatus.Text = failed.Count == 0 ? "" : "Already used by another app: " + string.Join(", ", failed);
    }

    private static void Try(Action a)
    {
        try
        {
            a();
        }
        catch (Exception ex)
        {
            Log.Error("Setting", ex);
        }
    }

    private static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Open " + target, ex);
        }
    }
}
