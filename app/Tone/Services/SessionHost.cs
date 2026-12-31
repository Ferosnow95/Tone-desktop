using Tone.Core;
using Tone.Diagnostics;
using Tone.Engine;

namespace Tone.Services;

/// <summary>The app's one <see cref="ToneSession"/>, following the playing output and the power switch.</summary>
public static class SessionHost
{
    private static readonly WindowsOutput s_output = new();
    private static string s_key = "";

    public static ToneSession? Session { get; private set; }
    public static ProfileStore? Store { get; private set; }
    public static FxRepo? Repo { get; private set; }
    public static Convolvers? Impulses { get; private set; }

    /// <summary>The bundled scripts, responses and lists.</summary>
    public static string Assets { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "Sound");

    public static string UserFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tone");

    /// <summary>The stores work without the engine; <see cref="Start"/> adds the running sound.</summary>
    public static void Init(string? folder = null)
    {
        if (Store != null)
        {
            return;
        }
        var data = folder ?? Settings.Folder;
        var user = folder ?? UserFolder;
        Store = new ProfileStore(data, user);
        Repo = new FxRepo(data, Assets, userFolder: user);
        Impulses = new Convolvers(user, Assets);
    }

    public static void Start(bool power, Microsoft.UI.Dispatching.DispatcherQueue queue)
    {
        if (Session != null)
        {
            return;
        }
        try
        {
            Init();
            Session = new ToneSession(new NativeChain(), Store!, Repo!, Impulses!, Assets, s_output.Volume);
            Session.SetPower(power);
            Session.SpectrumWanted = Live.SpectrumShown;
            var pending = 0;
            Session.Updated += state =>
            {
                // one update in flight is enough: a busy window skips the rest
                if (Interlocked.Exchange(ref pending, 1) == 0 &&
                    !queue.TryEnqueue(() => { pending = 0; Live.SetState(state); }))
                {
                    pending = 0;
                }
            };
            OutputState.DevicesChanged += Follow;
            Follow();
        }
        catch (Exception ex)
        {
            Log.Error("Start sound session", ex);
        }
    }

    private static void Follow()
    {
        if (OutputState.Active is not { } d)
        {
            return;
        }
        var route = WindowsOutput.Route(d.Id, d.Name, d.FormFactor);
        if (route.Key != s_key)
        {
            s_key = route.Key;
            Session?.SetOutput(route);
        }
    }

    /// <summary>Saves what is pending; call before the engine shuts down.</summary>
    public static void Stop()
    {
        OutputState.DevicesChanged -= Follow;
        Session?.Dispose();
        Session = null;
        s_key = "";
    }
}
