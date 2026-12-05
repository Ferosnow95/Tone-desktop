using System.Runtime.InteropServices;
using Tone.Diagnostics;

namespace Tone.Services;

/// <summary>Global hotkeys via RegisterHotKey, delivered through a subclass of the main window.</summary>
public static partial class Hotkeys
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 1, ModControl = 2, ModShift = 4, ModWin = 8, ModNoRepeat = 0x4000;
    private static IntPtr s_hwnd;
    private static SubclassProc? s_proc;
    private static readonly Dictionary<int, Action> s_actions = [];

    private delegate IntPtr SubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr hwnd, int id);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, IntPtr id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static void Attach(IntPtr hwnd)
    {
        s_hwnd = hwnd;
        s_proc = Proc;
        SetWindowSubclass(hwnd, s_proc, 1, IntPtr.Zero);
    }

    private static IntPtr Proc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data)
    {
        if (msg == WmHotkey && s_actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Log.Error("Hotkey", ex);
            }
            return IntPtr.Zero;
        }
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>Registers the given "Ctrl+Alt+P"-style bindings, replacing earlier ones. Returns the ones that failed.</summary>
    public static List<string> Register(IEnumerable<(string Binding, Action Action)> bindings)
    {
        foreach (var id in s_actions.Keys)
        {
            UnregisterHotKey(s_hwnd, id);
        }
        s_actions.Clear();
        var failed = new List<string>();
        int next = 0xB000;
        foreach (var (binding, action) in bindings)
        {
            if (!TryParse(binding, out uint mods, out uint vk) || !RegisterHotKey(s_hwnd, next, mods | ModNoRepeat, vk))
            {
                failed.Add(binding);
                continue;
            }
            s_actions[next++] = action;
        }
        return failed;
    }

    public static bool TryParse(string binding, out uint mods, out uint vk)
    {
        mods = 0;
        vk = 0;
        foreach (var raw in binding.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= ModControl; break;
                case "alt": mods |= ModAlt; break;
                case "shift": mods |= ModShift; break;
                case "win": mods |= ModWin; break;
                default:
                    string k = raw.ToUpperInvariant();
                    if (k.Length == 1 && char.IsLetterOrDigit(k[0]))
                    {
                        vk = k[0];
                    }
                    else if (k.StartsWith('F') && int.TryParse(k[1..], out int f) && f is >= 1 and <= 24)
                    {
                        vk = (uint)(0x6F + f);
                    }
                    else
                    {
                        return false;
                    }
                    break;
            }
        }
        return vk != 0 && mods != 0;
    }
}
