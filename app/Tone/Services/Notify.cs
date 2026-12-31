using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Tone.Diagnostics;

namespace Tone.Services;

/// <summary>Windows notifications. False means none was shown and the app has to say it itself.</summary>
public static class Notify
{
    private static bool s_registered;

    public static bool Show(string title, string message)
    {
        try
        {
            if (!Settings.Current.Notifications || !AppNotificationManager.IsSupported())
            {
                return false;
            }
            var manager = AppNotificationManager.Default;
            if (!s_registered)
            {
                // the handler has to be there before Register, or a click starts a second copy
                manager.NotificationInvoked += (_, _) => App.Main?.DispatcherQueue.TryEnqueue(App.Main.ShowFromTray);
                manager.Register();
                s_registered = true;
            }
            if (manager.Setting != AppNotificationSetting.Enabled)
            {
                return false;
            }
            manager.Show(new AppNotificationBuilder().AddText(title).AddText(message).BuildNotification());
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Notification", ex);
            return false;
        }
    }
}
