using Microsoft.UI.Xaml.Controls;
using Tone.Audio;
using Tone.Services;

namespace Tone.Controls;

/// <summary>What right click, Shift+F10, the menu key or a long press offers on an output or input.</summary>
public static class DeviceMenu
{
    public static MenuFlyout For(Func<string?> device)
    {
        var menu = new MenuFlyout();
        menu.Opening += (_, _) => Fill(menu, device());
        return menu;
    }

    private static void Fill(MenuFlyout menu, string? id)
    {
        menu.Items.Clear();
        if (id == null || OutputState.Find(id) is not { } d)
        {
            return;
        }
        bool input = OutputState.IsInput(id);
        var list = input ? OutputState.Inputs : OutputState.Outputs;
        int at = list.Select(x => x.Id).ToList().IndexOf(d.Id);
        bool on = OutputState.IsOn(d);

        var use = new ToggleMenuFlyoutItem { Text = "Use this device", IsChecked = d.IsOutput };
        use.Click += (_, _) => OutputState.Use(id);
        menu.Items.Add(use);
        Add(menu, on ? "Turn off in Windows" : "Turn on", () => OutputState.SetEnabled(id, !on));
        var mute = new ToggleMenuFlyoutItem { Text = "Mute", IsChecked = CoreAudio.GetMute(d.Id), IsEnabled = !OutputState.IsDisabled(d) };
        mute.Click += (_, _) => CoreAudio.SetMute(d.Id, mute.IsChecked);
        menu.Items.Add(mute);
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "Move up", () => OutputState.Move(id, -1), at > 0);
        Add(menu, "Move down", () => OutputState.Move(id, 1), at >= 0 && at < list.Count - 1);
        // only what the engine remembers while it is not connected can be forgotten
        if (!input && !d.IsConnected && OutputState.AllDevices.Any(x => x.Id == d.Id))
        {
            Add(menu, "Forget", () => OutputState.Forget(d.Id));
        }
    }

    private static void Add(MenuFlyout menu, string text, Action act, bool enabled = true)
    {
        var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
        item.Click += (_, _) => act();
        menu.Items.Add(item);
    }
}
