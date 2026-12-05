using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Tone.Controls;

namespace Tone.Shell;

/// <summary>
/// Borderless window hosting a <see cref="QuickPanel"/>: the tray flyout (hides when it loses focus)
/// or the mini window (always on top, draggable by its panel).
/// </summary>
public sealed partial class QuickWindow : Window
{
    private readonly bool _mini;
    public QuickPanel Panel { get; }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out POINT p);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    public QuickWindow(bool mini)
    {
        _mini = mini;
        Title = mini ? "Tone mini" : "Tone";
        Panel = new QuickPanel(mini);
        Content = Panel;
        SystemBackdrop = new TintedMicaBackdrop();

        var presenter = OverlappedPresenter.CreateForDialog();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, mini);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = mini;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Tone.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(Scale(mini ? 300 : 380), Scale(mini ? 380 : 520)));

        if (!mini)
        {
            Activated += (_, e) =>
            {
                if (e.WindowActivationState == WindowActivationState.Deactivated)
                {
                    AppWindow.Hide();
                }
            };
        }
        AppWindow.Closing += (_, e) =>
        {
            e.Cancel = true;
            AppWindow.Hide();
        };
    }

    private int Scale(int px)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        uint dpi = GetDpiForWindow(hwnd);
        return (int)(px * (dpi == 0 ? 96 : dpi) / 96.0);
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>Shows the flyout above the tray, near the cursor, inside the work area.</summary>
    public void ShowNearTray()
    {
        GetCursorPos(out var p);
        var area = DisplayArea.GetFromPoint(new Windows.Graphics.PointInt32(p.X, p.Y), DisplayAreaFallback.Primary).WorkArea;
        var size = AppWindow.Size;
        int x = Math.Clamp(p.X - size.Width / 2, area.X + 8, area.X + area.Width - size.Width - 8);
        int y = area.Y + area.Height - size.Height - 8;
        AppWindow.Move(new Windows.Graphics.PointInt32(x, y));
        Panel.Refresh();
        AppWindow.Show();
        Activate();
    }

    public void ShowMini()
    {
        Panel.Refresh();
        AppWindow.Show();
        Activate();
    }
}
