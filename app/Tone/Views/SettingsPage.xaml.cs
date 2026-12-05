using System.Diagnostics;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tone.Controls;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Services;

namespace Tone.Views;

/// <summary>App-wide settings, grouped, with a jump list in the right column.</summary>
public sealed partial class SettingsPage : Page, IEngineAware
{
    private readonly StackPanel _main = new() { Spacing = 6, Padding = new Thickness(0, 0, 12, 24) };
    private readonly ScrollViewer _scroll;
    private readonly Dictionary<string, FrameworkElement> _anchors = [];
    private readonly TextBlock _hotkeyStatus = Ui.Label("");

    public SettingsPage()
    {
        InitializeComponent();
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _main };
        Shell.Qualifier = "App";
        Shell.MainContent = _scroll;
        Build();
    }

    public void Refresh()
    {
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
        Card("Notifications", "Show a message when the output changes.", Toggle(S.Notifications, v => S.Notifications = v));
        var mini = Ui.Secondary("Open", (_, _) => App.Main?.ShowMini());
        Card("Mini window", "A small always-on-top window with the quick controls.", mini);

        Group("Devices and failover");
        Card("Switch to next output on disconnect", "When the playing output goes away, the next one in the Outputs column takes over.", Toggle(S.Failover, v => S.Failover = v));
        Card("Prioritize new devices", "Newly connected outputs go to the top of the list.", Toggle(S.PrioritizeNew, v =>
        {
            S.PrioritizeNew = v;
            Try(() => ToneEngine.SetPrioritizeNewDevices(v));
        }));
        var forgotten = Ui.Secondary("Forget disconnected", (_, _) =>
        {
            foreach (var d in OutputState.AllDevices.Where(d => !d.IsConnected).ToList())
            {
                OutputState.Forget(d.Id);
            }
        });
        Card("Disconnected devices", "Remove outputs that aren't connected from the priority list.", forgotten);

        Group("Keyboard shortcuts");
        Card("Global shortcuts", "Work from any app.", Toggle(S.HotkeysEnabled, v =>
        {
            S.HotkeysEnabled = v;
            ApplyHotkeys();
        }));
        HotkeyCard("Processing on or off", () => S.Hotkeys.TogglePower, v => S.Hotkeys.TogglePower = v);
        HotkeyCard("Next output", () => S.Hotkeys.NextOutput, v => S.Hotkeys.NextOutput = v);
        HotkeyCard("Next mode", () => S.Hotkeys.NextMode, v => S.Hotkeys.NextMode = v);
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
        Card("Version", $"Tone {Updater.CurrentVersion} · {(Updater.IsInstalled ? "installed" : "portable")}", check);

        Group("About and support");
        Card("Source code", "github.com/Ferosnow95/Tone-desktop", Ui.Secondary("Open", (_, _) => Open("https://github.com/Ferosnow95/Tone-desktop")));
        Card("Report a problem", "Opens a new issue. Attach tone.log if you can.", Ui.Secondary("Open", (_, _) => Open("https://github.com/Ferosnow95/Tone-desktop/issues/new")));
        Card("Changelog", null, Ui.Secondary("Open", (_, _) => Open("https://github.com/Ferosnow95/Tone-desktop/releases")));
        Card("Licence", "AGPL-3.0. Audio engine based on FxSound.", Ui.Value("AGPL-3.0"));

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
        var resetEq = Ui.Secondary("Reset effect chains", (_, _) =>
        {
            S.Global = new OutputProfile { LinkGlobal = false };
            S.Outputs.Clear();
            OutputState.ProfileEdited(null);
            OutputState.ApplyActive();
        });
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
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                Settings.Reset();
                OutputState.ApplyActive();
                Frame.Navigate(typeof(SettingsPage));
            }
        });
        resetAll.Margin = new Thickness(0, 8, 0, 0);
        jump.Children.Add(resetAll);
        Shell.DetailsContent = jump;
    }

    private void HotkeyCard(string header, Func<string> get, Action<string> set)
    {
        var box = new TextBox { Text = get(), Width = 170, Height = 32 };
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
