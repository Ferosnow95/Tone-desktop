using System.Windows.Input;
using H.NotifyIcon;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Tone.Controls;
using Tone.Diagnostics;
using Tone.Services;

namespace Tone.Shell;

internal sealed class Command(Action action) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => action();
}

/// <summary>Notification-area icon: left click opens the quick flyout, right click a short menu.</summary>
public sealed class Tray : IDisposable
{
    private readonly TaskbarIcon _icon;
    private readonly MainWindow _main;
    private QuickWindow? _flyout;
    private QuickWindow? _mini;

    public Tray(MainWindow main)
    {
        _main = main;
        _icon = new TaskbarIcon
        {
            ToolTipText = "Tone",
            IconSource = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Tone.ico"))),
            NoLeftClickDelay = true,
            LeftClickCommand = new Command(ShowFlyout),
            ContextMenuMode = ContextMenuMode.PopupMenu,
        };
        BuildMenu();
        _icon.ForceCreate();
        main.PowerChanged += BuildMenu;
    }

    private void BuildMenu()
    {
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem { Text = Settings.Current.Power ? "Turn off" : "Turn on", Command = new Command(() => _main.SetPower(!Settings.Current.Power)) });
        menu.Items.Add(new MenuFlyoutItem { Text = "Next output", Command = new Command(OutputState.NextOutput) });
        var mode = new MenuFlyoutSubItem { Text = "Mode" };
        foreach (var m in QuickPanel.Modes)
        {
            string name = m;
            mode.Items.Add(new MenuFlyoutItem { Text = (Settings.Current.Mode == m ? "✓ " : "") + m, Command = new Command(() => { Settings.Current.Mode = name; QuickPanel.ApplyMode(name); BuildMenu(); }) });
        }
        menu.Items.Add(mode);
        var presets = new MenuFlyoutSubItem { Text = "Preset" };
        try
        {
            foreach (var p in Presets.List().Take(20))
            {
                var preset = p;
                presets.Items.Add(new MenuFlyoutItem { Text = p.Name, Command = new Command(() => Presets.ApplyTo(preset, OutputState.ActiveId)) });
            }
        }
        catch (Exception ex)
        {
            Log.Error("Tray presets", ex);
        }
        menu.Items.Add(presets);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "Open Tone", Command = new Command(_main.ShowFromTray) });
        menu.Items.Add(new MenuFlyoutItem { Text = "Exit", Command = new Command(_main.ExitApp) });
        _icon.ContextFlyout = menu;
    }

    public void ShowFlyout()
    {
        if (_flyout == null)
        {
            _flyout = new QuickWindow(false);
            _flyout.Panel.OpenRequested += () => { _flyout.AppWindow.Hide(); _main.ShowFromTray(); };
            _flyout.Panel.MiniRequested += () => { _flyout.AppWindow.Hide(); ShowMini(); };
        }
        _flyout.ShowNearTray();
    }

    public void ShowMini()
    {
        if (_mini == null)
        {
            _mini = new QuickWindow(true);
            _mini.Panel.OpenRequested += () => { _mini.AppWindow.Hide(); _main.ShowFromTray(); };
        }
        _mini.ShowMini();
    }

    public void Dispose()
    {
        _icon.Dispose();
        _flyout?.Close();
        _mini?.Close();
    }
}
