using Microsoft.UI.Dispatching;
using Tone.Audio;
using Tone.Core;
using Tone.Diagnostics;
using Tone.Engine;

namespace Tone.Services;

/// <summary>
/// Shared app state: the outputs and inputs in priority order, which output is selected in the column (whose effects
/// are shown) and which devices are in use (where the sound goes and comes from).
/// </summary>
public static class OutputState
{
    private static IDeviceSystem s_system = new RealDevices();
    private static DispatcherQueueTimer? s_timer;
    private static string? s_lastActive;
    private static List<WindowsEntry> s_windowsOutputs = [];
    private static List<WindowsEntry> s_windowsInputs = [];
    private static string? s_defaultOutput;
    private static string? s_defaultInput;
    private static int s_reading;
    private static bool s_polling;
    private static int s_switching;
    private static bool? s_chosenPresent;
    private static string? s_logged;
    /// <summary>Switches that Windows has not carried out yet, shown as the user set them.</summary>
    private static readonly Dictionary<string, bool> s_pending = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every output the engine remembers.</summary>
    public static IReadOnlyList<DeviceInfo> AllDevices { get; private set; } = [];

    /// <summary>
    /// Connected and disabled outputs in priority order. <see cref="DeviceInfo.IsOutput"/> marks the one in use.
    /// </summary>
    public static IReadOnlyList<DeviceInfo> Outputs { get; private set; } = [];

    /// <summary>Recording devices, on or disabled. <see cref="DeviceInfo.IsOutput"/> marks the one in use.</summary>
    public static IReadOnlyList<DeviceInfo> Inputs { get; private set; } = [];

    public static string? SelectedId { get; private set; }

    /// <summary>Devices Windows has disabled.</summary>
    private static readonly HashSet<string> s_disabled = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Set while the user drags a card, so the periodic refresh doesn't fight the drag.</summary>
    public static bool Paused { get; set; }

    public static bool IsDisabled(DeviceInfo d) => s_pending.TryGetValue(d.Id, out bool on) ? !on : s_disabled.Contains(d.Id);

    /// <summary>Enabled in Windows but left out of Tone.</summary>
    public static bool IsUnused(DeviceInfo d) => !s_pending.ContainsKey(d.Id) && !s_disabled.Contains(d.Id) && d.IsExcluded;

    /// <summary>What the card's switch shows: enabled in Windows and used by Tone.</summary>
    public static bool IsOn(DeviceInfo d) => !IsDisabled(d) && !IsUnused(d);

    public static DeviceInfo? Find(string id) =>
        Outputs.FirstOrDefault(d => Endpoints.SameId(d.Id, id)) ?? Inputs.FirstOrDefault(d => Endpoints.SameId(d.Id, id));

    public static bool IsInput(string id) => Inputs.Any(d => Endpoints.SameId(d.Id, id));

    /// <summary>The output that played before the last switch (for Undo).</summary>
    public static string? PreviousActiveId { get; private set; }

    public static DateTime? LastSwitch { get; private set; }

    public static string NameOf(string? id) =>
        id != null && (Find(id) ?? AllDevices.FirstOrDefault(d => d.Id == id)) is { } d ? ShortName(d) : "";

    public static string? ActiveId => Outputs.FirstOrDefault(d => d.IsOutput)?.Id;

    public static DeviceInfo? Selected => Outputs.FirstOrDefault(d => d.Id == SelectedId);

    public static DeviceInfo? Active => Outputs.FirstOrDefault(d => d.IsOutput);

    /// <summary>The device list, a switch or a device in use changed.</summary>
    public static event Action? DevicesChanged;

    /// <summary>A different output was selected in the column.</summary>
    public static event Action? SelectionChanged;

    /// <summary>Windows did not do what was asked; the text says what.</summary>
    public static event Action<string>? Failed;

    public static async void Start(DispatcherQueue queue)
    {
        try
        {
            await ReadAsync();
            StartOn();
        }
        catch (Exception ex)
        {
            Log.Error("Start outputs", ex);
        }
        Poll(queue);
    }

    /// <summary>The demo's devices, read at once so that the page has them.</summary>
    public static void StartDemo(DispatcherQueue queue)
    {
        s_system = new DemoDevices();
        Store(s_system.Windows(false), s_system.Windows(true), s_system.Default(false), s_system.Default(true));
        StartOn();
        // the demo shows the notice of a switch
        PreviousActiveId = Outputs.FirstOrDefault(o => !o.IsOutput && IsOn(o))?.Id;
        LastSwitch = DateTime.Now;
        DevicesChanged?.Invoke();
        Poll(queue);
    }

    private static void Poll(DispatcherQueue queue)
    {
        if (s_timer != null)
        {
            return;
        }
        s_timer = queue.CreateTimer();
        s_timer.Interval = TimeSpan.FromSeconds(2);
        s_timer.Tick += async (_, _) =>
        {
            if (s_polling || Paused || !s_system.Available)
            {
                return;
            }
            s_polling = true;
            try
            {
                await ReadAsync();
                Refresh();
            }
            finally
            {
                s_polling = false;
            }
        };
        s_timer.Start();
    }

    // Windows is asked off the UI thread; a read that a newer one overtook is dropped.
    private static async Task ReadAsync()
    {
        int reading = ++s_reading;
        var system = s_system;
        var (outputs, inputs, defaultOutput, defaultInput) =
            await Task.Run(() => (system.Windows(false), system.Windows(true), system.Default(false), system.Default(true)));
        if (reading == s_reading)
        {
            Store(outputs, inputs, defaultOutput, defaultInput);
        }
    }

    private static void Store(List<WindowsEntry>? outputs, List<WindowsEntry>? inputs, string? defaultOutput, string? defaultInput)
    {
        // a failed read keeps the last good list
        s_windowsOutputs = outputs ?? s_windowsOutputs;
        s_windowsInputs = inputs ?? s_windowsInputs;
        s_defaultOutput = defaultOutput;
        s_defaultInput = defaultInput;
    }

    private static (List<DeviceRow> Outputs, List<DeviceRow> Inputs, IReadOnlyList<EngineEntry> Engine) Build()
    {
        var engine = s_system.Engine();
        var s = Settings.Current;
        var (outputs, outputOrder) = DeviceList.Merge(engine, s_windowsOutputs, s.OutputOrder);
        var (inputs, inputOrder) = DeviceList.Merge([], s_windowsInputs, s.InputOrder, listActive: true);
        if (!outputOrder.SequenceEqual(s.OutputOrder) || !inputOrder.SequenceEqual(s.InputOrder))
        {
            s.OutputOrder = outputOrder;
            s.InputOrder = inputOrder;
            Settings.Save();
        }
        return (outputs, inputs, engine);
    }

    private static List<string> Usable(IEnumerable<DeviceRow> rows) =>
        rows.Where(r => r.Connected && !r.Excluded).Select(r => r.Id).ToList();

    // Start and processing switched on: the user's choice if it can play, else the top of the list.
    private static void StartOn(string reason = "start")
    {
        if (!s_system.Available)
        {
            return;
        }
        try
        {
            var rows = Build().Outputs;
            if (Settings.Current.Power && OutputChoice.Preferred(Usable(rows), Settings.Current.ChosenOutput) is { } id)
            {
                Send(id, reason);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Choose output", ex);
        }
        Refresh();
    }

    public static async void PowerSwitched(bool on)
    {
        try
        {
            await ReadAsync();
            if (on)
            {
                StartOn();
            }
            else
            {
                Refresh();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Power switched", ex);
        }
    }

    public static void Refresh()
    {
        if (!s_system.Available || Paused)
        {
            return;
        }
        try
        {
            var (outputs, inputs, engine) = Build();
            bool power = Settings.Current.Power;

            var usable = Usable(outputs);
            string? chosen = Settings.Current.ChosenOutput;
            bool chosenNow = usable.Any(id => Endpoints.SameId(id, chosen ?? ""));
            bool cameBack = s_chosenPresent == false && chosenNow;
            s_chosenPresent = chosenNow;
            if (power && s_switching == 0)
            {
                var playing = outputs.FirstOrDefault(r => r.Output && !r.Excluded)?.Id;
                if (OutputChoice.OnChange(usable, chosen, playing, cameBack, Settings.Current.PrioritizeNew, Settings.Current.Failover) is { } next
                    && Send(next, "failover"))
                {
                    (outputs, inputs, engine) = Build();
                }
                if (outputs.Any(r => r.Output))
                {
                    s_logged = null;
                }
            }

            // with processing off the sound goes to Windows' default device
            var inUse = power ? outputs.FirstOrDefault(r => r.Output)?.Id
                : outputs.FirstOrDefault(r => r.Connected && Endpoints.SameId(r.Id, s_defaultOutput ?? ""))?.Id;
            var inputInUse = inputs.FirstOrDefault(r => r.Connected && Endpoints.SameId(r.Id, s_defaultInput ?? ""))?.Id;
            Publish(outputs, inputs, engine, inUse, inputInUse);
        }
        catch (Exception ex)
        {
            Log.Error("Refresh outputs", ex);
        }
    }

    private static DeviceInfo Info(DeviceRow r, string? inUse) => new(r.Id, r.Name, r.FormFactor,
        (r.Connected ? NativeMethods.DeviceConnected : 0) | (r.Excluded ? NativeMethods.DeviceExcluded : 0) |
        (r.Id == inUse ? NativeMethods.DeviceOutput : 0));

    private static void Publish(List<DeviceRow> outputRows, List<DeviceRow> inputRows, IReadOnlyList<EngineEntry> engine,
        string? inUse, string? inputInUse)
    {
        var outputs = outputRows.Select(r => Info(r, inUse)).ToList();
        var inputs = inputRows.Select(r => Info(r, inputInUse)).ToList();
        var disabled = outputRows.Concat(inputRows).Where(r => r.Disabled).Select(r => r.Id).ToList();
        bool changed = !outputs.SequenceEqual(Outputs) || !inputs.SequenceEqual(Inputs) || !s_disabled.SetEquals(disabled);
        s_disabled.Clear();
        s_disabled.UnionWith(disabled);
        AllDevices = engine.Select(e => new DeviceInfo(e.Id, e.Name, e.FormFactor,
            (e.Connected ? NativeMethods.DeviceConnected : 0) | (e.Excluded ? NativeMethods.DeviceExcluded : 0))).ToList();
        Outputs = outputs;
        Inputs = inputs;

        if (SelectedId == null || outputs.All(o => o.Id != SelectedId))
        {
            SelectedId = (outputs.FirstOrDefault(o => o.IsOutput) ?? outputs.FirstOrDefault())?.Id;
            SelectionChanged?.Invoke();
        }

        string? active = ActiveId;
        if (active != null && active != s_lastActive)
        {
            if (s_lastActive != null)
            {
                PreviousActiveId = s_lastActive;
                LastSwitch = DateTime.Now;
            }
            s_lastActive = active;
        }
        if (changed)
        {
            DevicesChanged?.Invoke();
        }
    }

    public static void Select(string id)
    {
        if (SelectedId == id)
        {
            return;
        }
        SelectedId = id;
        SelectionChanged?.Invoke();
    }

    private static bool Send(string id, string reason)
    {
        // a failover that does not take is tried again on every refresh: logged once
        var line = $"Output switch ({reason}): {NameOf(id)} {id}";
        if (reason != "failover" || line != s_logged)
        {
            Log.Info(line);
        }
        s_logged = line;
        try
        {
            if (!Settings.Current.Power)
            {
                return s_system.SetDefault(id);
            }
            s_system.SetOutput(id);
            return true;
        }
        catch (Exception ex)
        {
            Log.Failure("Set output", ex);
            return false;
        }
    }

    /// <summary>The user's "Use this device", for outputs and inputs. A device that is off is turned on first.</summary>
    public static async void Use(string id)
    {
        if (Find(id) is not { } d)
        {
            return;
        }
        bool input = IsInput(id);
        string name = ShortName(d);
        s_switching++;
        try
        {
            if (!IsOn(d) && !await TurnAsync(id, true))
            {
                return;
            }
            bool sent;
            if (input)
            {
                Log.Info($"Input switch (user): {name} {id}");
                sent = s_system.SetDefault(id);
            }
            else
            {
                Settings.Current.ChosenOutput = id;
                Settings.Save();
                s_chosenPresent = true;
                sent = Send(id, "user");
            }
            // it counts once the sound has really moved
            if (!sent || !await WaitAsync(() => Find(id)?.IsOutput == true, TimeSpan.FromSeconds(2)))
            {
                Report($"Windows did not switch to {name}");
            }
        }
        catch (Exception ex)
        {
            Log.Failure("Use device", ex);
        }
        finally
        {
            s_switching--;
        }
    }

    private static async Task<bool> WaitAsync(Func<bool> done, TimeSpan limit)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            await ReadAsync();
            Refresh();
            if (done())
            {
                return true;
            }
            if (clock.Elapsed > limit)
            {
                return false;
            }
            await Task.Delay(150);
        }
    }

    private static void Report(string text)
    {
        Log.Info(text);
        Core.ReassertLog.Add("error", null, null, text);
        Failed?.Invoke(text);
    }

    /// <summary>The switch on a card: off disables the device in Windows, on enables it and has Tone use it again.</summary>
    public static async void SetEnabled(string id, bool enabled)
    {
        bool wasPlaying = Endpoints.SameId(id, ActiveId ?? "");
        s_switching++;
        try
        {
            if (await TurnAsync(id, enabled) && !enabled && wasPlaying && Settings.Current.Power
                && Usable(Build().Outputs).FirstOrDefault() is { } next && Send(next, "failover"))
            {
                await ReadAsync();
                Refresh();
            }
        }
        catch (Exception ex)
        {
            Log.Failure("Enable device", ex);
        }
        finally
        {
            s_switching--;
            // an output switched on when none was playing takes over now
            Refresh();
        }
    }

    private static async Task<bool> TurnAsync(string id, bool on)
    {
        if (Find(id) is not { } d)
        {
            return false;
        }
        bool excluded = d.IsExcluded, input = IsInput(id);
        string name = ShortName(d);
        // the card shows the new state at once
        s_pending[id] = on;
        DevicesChanged?.Invoke();
        try
        {
            int hr = s_system.SetEnabled(id, on);
            if (hr != 0)
            {
                Report($"Windows would not turn {name} {(on ? "on" : "off")} (error 0x{hr:X8})");
                return false;
            }
            if (on && excluded && !input)
            {
                s_system.SetExcluded(id, false);
            }
            bool done = await WaitAsync(() => s_disabled.Contains(id) != on &&
                (!on || (input ? Inputs : Outputs).Any(x => Endpoints.SameId(x.Id, id) && x.IsConnected)), TimeSpan.FromSeconds(3));
            if (!done)
            {
                Report($"Windows did not turn {name} {(on ? "on" : "off")}");
            }
            return done;
        }
        finally
        {
            // back to what the device really is
            s_pending.Remove(id);
            DevicesChanged?.Invoke();
        }
    }

    /// <summary>Puts the listed outputs or inputs in a new order. The top output takes over if none was chosen.</summary>
    public static void Reorder(IReadOnlyList<string> listed, bool inputs = false)
    {
        try
        {
            var s = Settings.Current;
            if (inputs)
            {
                s.InputOrder = DeviceList.Reorder(s.InputOrder, listed);
            }
            else
            {
                s.OutputOrder = DeviceList.Reorder(s.OutputOrder, listed);
                // the engine's priorities follow, for the devices it knows
                var known = new HashSet<string>(AllDevices.Select(d => d.Id), StringComparer.OrdinalIgnoreCase);
                int i = 0;
                foreach (var id in s.OutputOrder.Where(known.Contains))
                {
                    s_system.SetPriority(id, i++);
                }
            }
            Settings.Save();
            if (inputs)
            {
                Refresh();
            }
            else
            {
                StartOn("user");
            }
        }
        catch (Exception ex)
        {
            Log.Failure("Reorder devices", ex);
        }
    }

    public static void Move(string id, int by)
    {
        bool input = IsInput(id);
        var ids = (input ? Inputs : Outputs).Select(d => d.Id).ToList();
        int from = ids.IndexOf(id), to = from + by;
        if (from < 0 || to < 0 || to >= ids.Count)
        {
            return;
        }
        (ids[from], ids[to]) = (ids[to], ids[from]);
        Reorder(ids, input);
    }

    public static void Forget(string id)
    {
        try
        {
            s_system.Forget(id);
            CoreAudio.Forget(id);
            Settings.Current.OutputOrder.RemoveAll(x => Endpoints.SameId(x, id));
            Settings.Save();
            Refresh();
        }
        catch (Exception ex)
        {
            Log.Failure("Forget output", ex);
        }
    }

    /// <summary>Uses the next switched-on output after the playing one (tray and hotkey).</summary>
    public static void NextOutput()
    {
        var usable = Outputs.Where(o => o.IsConnected && IsOn(o)).ToList();
        if (usable.Count == 0)
        {
            return;
        }
        int i = usable.FindIndex(o => o.IsOutput);
        Use(usable[(i + 1) % usable.Count].Id);
    }

    public static string Glyph(DeviceInfo d)
    {
        string s = (d.FormFactor + " " + d.Name).ToLowerInvariant();
        if (s.Contains("headphone") || s.Contains("headset") || s.Contains("earbud") || s.Contains("buds"))
        {
            return "\uE7F6";
        }
        if (s.Contains("hdmi") || s.Contains("display") || s.Contains("monitor") || s.Contains("tv"))
        {
            return "\uE7F4";
        }
        return "\uE7F5";
    }

    public static string ShortName(DeviceInfo d)
    {
        // "Headphones (WH-1000XM6)" -> name "Headphones", meta "WH-1000XM6".
        int i = d.Name.IndexOf(" (", StringComparison.Ordinal);
        return i > 0 ? d.Name[..i] : d.Name;
    }

    public static string Meta(DeviceInfo d)
    {
        int i = d.Name.IndexOf(" (", StringComparison.Ordinal);
        string inner = i > 0 && d.Name.EndsWith(')') ? d.Name[(i + 2)..^1] : "";
        return string.IsNullOrEmpty(inner) ? d.FormFactor : inner;
    }
}
