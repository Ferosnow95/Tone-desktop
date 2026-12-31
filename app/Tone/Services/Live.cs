using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Tone.Core;
using Tone.Diagnostics;
using Tone.Engine;

namespace Tone.Services;

/// <summary>
/// What the pages show and edit: the profile of the output selected in the Outputs column, and the running sound
/// of the output that plays. Everything here belongs to the UI thread.
/// </summary>
public static class Live
{
    private static DispatcherQueue? s_queue;
    private static DispatcherTimer? s_save;
    private static (string Key, Profile Profile)? s_unsaved;
    private static long s_editedAt = -10_000;
    private static int s_spectrum;

    public static RouteInfo Route { get; private set; } = RouteInfo.Unknown;
    public static DeviceClass Cls { get; private set; } = DeviceClass.Speaker;
    public static Profile Profile { get; private set; } = WindowsStart.Profile;
    public static bool Linked { get; private set; } = true;
    public static UiSettings Ui { get; private set; } = new();
    /// <summary>The running sound; null until audio has gone through.</summary>
    public static SessionState? State { get; private set; }
    /// <summary>The corrections assigned to the selected output.</summary>
    public static AutoEqAssign? AutoEq { get; private set; }
    public static DdcAssign? Ddc { get; private set; }
    private static string s_stamp = "";
    /// <summary>The parametric point being edited.</summary>
    public static int Band { get; set; }

    /// <summary>The selected profile changed; true when controls have to be rebuilt, false while one is being dragged.</summary>
    public static event Action<bool>? Changed;
    public static event Action? StateChanged;
    public static event Action? UiChanged;

    public static ProfileStore Store => SessionHost.Store!;
    public static FxRepo Repo => SessionHost.Repo!;
    public static Convolvers Impulses => SessionHost.Impulses!;

    public static HttpClient Http { get; } = CreateHttp();
    private static AutoEqRepo? s_autoEq;
    private static DdcRepo? s_ddc;
    public static AutoEqRepo AutoEqs => s_autoEq ??= new AutoEqRepo(Settings.Folder, Http);
    public static DdcRepo Ddcs => s_ddc ??= new DdcRepo(Settings.Folder, SessionHost.Assets, Http);

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Tone");
        return h;
    }

    /// <summary>Whether the selected output is the one that plays, so the meters and the sound belong to it.</summary>
    public static bool SelectedPlays => OutputState.SelectedId != null && OutputState.SelectedId == OutputState.ActiveId;

    public static void Start(DispatcherQueue queue)
    {
        if (s_queue != null)
        {
            return;
        }
        s_queue = queue;
        SessionHost.Init();
        var file = Path.Combine(Settings.Folder, "ui.json");
        Ui = UiSettings.FromJson(Core.Store.ReadJson(file));
        s_save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        s_save.Tick += (_, _) => Flush();
        OutputState.SelectionChanged += Reload;
        OutputState.DevicesChanged += Reload;
        Store.Changed += External;
        Repo.Changed += External;
        // a status line only: nothing has to be rebuilt
        FxStatus.Shared.Changed += () => s_queue?.TryEnqueue(() => Changed?.Invoke(false));
        Reload();
    }

    private static void External() => s_queue?.TryEnqueue(Reload);

    public static RouteInfo RouteOf(DeviceInfo d) => WindowsOutput.Route(d.Id, d.Name, d.FormFactor);

    public static void Reload()
    {
        if (s_queue == null)
        {
            return;
        }
        try
        {
            var route = OutputState.Selected is { } d ? RouteOf(d) : RouteInfo.Unknown;
            bool other = route.Key != Route.Key;
            if (other)
            {
                Flush();
                Band = 0;
                s_editedAt = -10_000;
            }
            var before = (Profile, Linked);
            Route = route;
            Cls = Store.ClassOverride(route.Key) ?? route.Cls;
            Linked = Store.Linked(route.Key);
            AutoEq = Store.AutoEqFor(route);
            Ddc = Store.DdcFor(route);
            // an edit that the control thread has not saved yet wins over what is stored
            if (s_unsaved == null && Environment.TickCount64 - s_editedAt > 900)
            {
                Profile = Store.Load(route.Key, Cls);
            }
            var stamp = $"{route.Key}|{Cls}|{AutoEq?.Profile.GetHashCode()}|{Ddc?.Data.GetHashCode()}|{Repo.HearingFor(route.Key)?.GetHashCode()}|{Repo.Scripts().Count}";
            var rebuild = other || stamp != s_stamp || before != (Profile, Linked);
            s_stamp = stamp;
            Changed?.Invoke(rebuild);
        }
        catch (Exception ex)
        {
            Log.Error("Load profile", ex);
        }
    }

    public static void Edit(Func<Profile, Profile> change, bool rebuild = true)
    {
        Profile = change(Profile);
        s_editedAt = Environment.TickCount64;
        if (SelectedPlays && SessionHost.Session is { } session)
        {
            session.SetProfile(Profile);
        }
        else
        {
            s_unsaved = (Route.Key, Profile);
            s_save?.Stop();
            s_save?.Start();
        }
        Changed?.Invoke(rebuild);
    }

    private static void Flush()
    {
        s_save?.Stop();
        if (s_unsaved is not { } u)
        {
            return;
        }
        s_unsaved = null;
        try
        {
            Store.Save(u.Key, u.Profile);
        }
        catch (Exception ex)
        {
            Log.Failure("Saving the settings", ex);
        }
    }

    public static void SetLinked(bool linked)
    {
        Flush();
        s_editedAt = -10_000;
        Store.SetLinked(Route.Key, linked, Cls);
        Reload();
    }

    /// <summary>Gives other outputs their own copy of the selected output's settings.</summary>
    public static void CopyTo(IEnumerable<DeviceInfo> outputs)
    {
        Flush();
        var p = Profile;
        foreach (var d in outputs)
        {
            var route = RouteOf(d);
            var cls = Store.ClassOverride(route.Key) ?? route.Cls;
            Store.SetLinked(route.Key, false, cls);
            Store.Save(route.Key, p);
        }
    }

    public static void ResetMeters()
    {
        if (App.Demo)
        {
            Demo.ResetMeters();
            return;
        }
        SessionHost.Session?.ResetMeters();
    }

    public static void SetState(SessionState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    /// <summary>The spectrum is only worked out while something shows it; every true needs a false.</summary>
    public static void WantSpectrum(bool on)
    {
        s_spectrum = Math.Max(0, s_spectrum + (on ? 1 : -1));
        if (SessionHost.Session is { } s)
        {
            s.SpectrumWanted = s_spectrum > 0;
        }
    }

    public static bool SpectrumShown => s_spectrum > 0;

    public static void SetUi(Func<UiSettings, UiSettings> change)
    {
        Ui = change(Ui);
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            Core.Store.Write(Path.Combine(Settings.Folder, "ui.json"), Ui.ToJson());
        }
        catch (Exception ex)
        {
            Log.Failure("Saving the interface settings", ex);
        }
        UiChanged?.Invoke();
    }

    /// <summary>Why an effect is not running, as the engine said it; null when nothing is wrong.</summary>
    public static string? Trouble(FxId id) => FxStatus.Shared.Flow.GetValueOrDefault(id) switch
    {
        FxState.Failed f => "Failed: " + f.Error,
        FxState.Unavailable u => "Not running: " + u.Why,
        _ => null,
    };

    public static string? ScriptTrouble(string id) => FxStatus.Shared.Scripts.GetValueOrDefault(id) switch
    {
        FxState.Failed f => "Failed: " + f.Error,
        FxState.Unavailable u => "Not running: " + u.Why,
        _ => null,
    };
}

/// <summary>Number formats, as on the phone.</summary>
public static class Fmt
{
    private static string Sign(float v) => v > 0 ? "+" : v < 0 ? "−" : "";
    private static string Num(float v, string f) => Math.Abs(v).ToString(f, System.Globalization.CultureInfo.InvariantCulture);
    public static string Sec(int ms) => Num(ms / 1000f, "0.0") + " s";
    public static string Db(float v) => Sign(v) + Num(v, "0") + " dB";
    public static string Db1(float v) => Sign(MathF.Round(v, 1)) + Num(v, "0.0") + " dB";
    public static string Pct(float f) => (int)Math.Round(f * 100) + "%";
    public static string Hz(float f) => f < 1000f ? $"{(int)Math.Round(f)} Hz" : (f / 1000f).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " kHz";
    public static string Balance(int b) => b == 0 ? "Centre" : b < 0 ? $"Left {-b}%" : $"Right {b}%";
}
