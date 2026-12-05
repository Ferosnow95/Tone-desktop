namespace Tone.Services;

/// <summary>Named mutex plus an event the second launch sets to bring the first window forward.</summary>
public static class SingleInstance
{
    private const string Name = "Tone.Desktop.Ferosnow95";
    private static Mutex? s_mutex;
    private static EventWaitHandle? s_show;

    public static bool TryClaim()
    {
        s_mutex = new Mutex(true, Name + ".Mutex", out bool created);
        s_show = new EventWaitHandle(false, EventResetMode.AutoReset, Name + ".Show");
        if (!created)
        {
            s_show.Set();
        }
        return created;
    }

    public static void Listen(Action show)
    {
        if (s_show == null)
        {
            return;
        }
        var thread = new Thread(() =>
        {
            while (s_show.WaitOne())
            {
                show();
            }
        })
        { IsBackground = true, Name = "Tone single instance" };
        thread.Start();
    }
}
