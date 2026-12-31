using Microsoft.UI.Dispatching;
using Tone.Audio;
using Tone.Diagnostics;
using Tone.Engine;

namespace Tone.Services;

/// <summary>
/// Shared app state: the connected outputs in priority order, which one is selected in the Outputs
/// column and which one is playing.
/// </summary>
public static class OutputState
{
    private static DispatcherQueueTimer? s_timer;
    private static string? s_lastActive;

    public static IReadOnlyList<DeviceInfo> AllDevices { get; private set; } = [];

    /// <summary>Connected outputs in priority order (excluded ones included, dimmed in the UI).</summary>
    public static IReadOnlyList<DeviceInfo> Outputs { get; private set; } = [];

    public static string? SelectedId { get; private set; }

    /// <summary>Outputs Windows has disabled (shown dimmed, toggle off).</summary>
    public static HashSet<string> DisabledIds { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Capture endpoints, enabled or disabled in Windows.</summary>
    public static IReadOnlyList<Endpoint> Inputs { get; private set; } = [];

    /// <summary>Set while the user drags a card, so the periodic refresh doesn't fight the drag.</summary>
    public static bool Paused { get; set; }

    public static bool IsDisabled(DeviceInfo d) => DisabledIds.Contains(d.Id);

    /// <summary>The output that played before the last switch (for Undo).</summary>
    public static string? PreviousActiveId { get; private set; }

    public static DateTime? LastSwitch { get; private set; }

    public static string NameOf(string? id) =>
        AllDevices.FirstOrDefault(d => d.Id == id) is { } d ? ShortName(d) : "";

    public static string? ActiveId => Outputs.FirstOrDefault(d => d.IsOutput)?.Id;

    /// <summary>Fixed outputs for the demo switch, which runs without the engine.</summary>
    public static void LoadDemo(IReadOnlyList<DeviceInfo> outputs, IEnumerable<string> disabled)
    {
        DisabledIds.Clear();
        DisabledIds.UnionWith(disabled);
        AllDevices = outputs;
        Outputs = outputs;
        SelectedId = outputs[0].Id;
        PreviousActiveId = outputs[^1].Id;
        LastSwitch = DateTime.Now;
        DevicesChanged?.Invoke();
        SelectionChanged?.Invoke();
    }

    public static DeviceInfo? Selected => Outputs.FirstOrDefault(d => d.Id == SelectedId);

    public static DeviceInfo? Active => Outputs.FirstOrDefault(d => d.IsOutput);

    /// <summary>The device list or the playing output changed.</summary>
    public static event Action? DevicesChanged;

    /// <summary>A different output was selected in the column.</summary>
    public static event Action? SelectionChanged;

    public static void Start(DispatcherQueue queue)
    {
        Refresh();
        s_timer ??= queue.CreateTimer();
        s_timer.Interval = TimeSpan.FromSeconds(2);
        s_timer.Tick += (_, _) => Refresh();
        s_timer.Start();
    }

    public static void Refresh()
    {
        if (!ToneEngine.IsAvailable || Paused)
        {
            return;
        }
        try
        {
            var all = ToneEngine.GetDevices();
            var outputs = all.Where(d => d.IsConnected).ToList();
            // Outputs disabled in Windows aren't known to the engine as connected: list them at the end.
            DisabledIds.Clear();
            foreach (var e in Endpoints.List(false).Where(e => !e.Enabled))
            {
                DisabledIds.Add(e.Id);
                if (outputs.All(o => !Endpoints.SameId(o.Id, e.Id)))
                {
                    outputs.Add(new DeviceInfo(e.Id, e.FullName, "", 0));
                }
            }
            var inputs = Endpoints.List(true);
            if (!inputs.SequenceEqual(Inputs))
            {
                Inputs = inputs;
                changed0 = true;
            }
            bool changed = changed0 || !SameList(outputs, Outputs);
            changed0 = false;
            AllDevices = all;
            Outputs = outputs;

            if (SelectedId == null || outputs.All(o => o.Id != SelectedId))
            {
                SelectedId = (outputs.FirstOrDefault(o => o.IsOutput) ?? outputs.FirstOrDefault())?.Id;
                SelectionChanged?.Invoke();
            }

            string? active = ActiveId;
            if (Settings.Current.Failover && Settings.Current.Power && active == null && outputs.Any(o => !o.IsExcluded && !IsDisabled(o)))
            {
                // The playing output went away: move to the next one in priority order.
                ToneEngine.SelectPreferredOutput();
            }
            if (active != s_lastActive)
            {
                if (s_lastActive != null && active != null)
                {
                    PreviousActiveId = s_lastActive;
                    LastSwitch = DateTime.Now;
                }
                s_lastActive = active;
                changed = true;
            }
            if (changed)
            {
                DevicesChanged?.Invoke();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Refresh outputs", ex);
        }
    }

    private static bool changed0;

    private static bool SameList(IReadOnlyList<DeviceInfo> a, IReadOnlyList<DeviceInfo> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First == p.Second);

    public static void Select(string id)
    {
        if (SelectedId == id)
        {
            return;
        }
        SelectedId = id;
        SelectionChanged?.Invoke();
    }

    /// <summary>Moves an output to a new position among the connected outputs and saves the engine order.</summary>
    public static void Reorder(IReadOnlyList<string> connectedOrder)
    {
        try
        {
            // Keep disconnected devices where they are; put the connected ones in their new order.
            var known = new HashSet<string>(AllDevices.Select(d => d.Id), StringComparer.OrdinalIgnoreCase);
            connectedOrder = connectedOrder.Where(known.Contains).ToList();
            var full = AllDevices.Select(d => d.Id).ToList();
            var connected = new HashSet<string>(connectedOrder);
            var queue = new Queue<string>(connectedOrder);
            for (int i = 0; i < full.Count; i++)
            {
                if (connected.Contains(full[i]) && queue.Count > 0)
                {
                    full[i] = queue.Dequeue();
                }
            }
            for (int i = 0; i < full.Count; i++)
            {
                ToneEngine.SetDevicePriority(full[i], i);
            }
            Refresh();
        }
        catch (Exception ex)
        {
            Log.Failure("Reorder outputs", ex);
        }
    }

    /// <summary>Enables or disables an endpoint in Windows (outputs and inputs).</summary>
    public static void SetEnabled(string id, bool enabled)
    {
        bool wasActive = Endpoints.SameId(id, ActiveId ?? "");
        if (!Endpoints.SetEnabled(id, enabled))
        {
            Core.ReassertLog.Add("error", null, null, $"Windows would not {(enabled ? "enable" : "disable")} the device");
            // puts its switch back to what the device really is
            DevicesChanged?.Invoke();
            return;
        }
        try
        {
            if (enabled && AllDevices.Any(d => Endpoints.SameId(d.Id, id) && d.IsExcluded))
            {
                ToneEngine.SetDeviceExcluded(id, false);
            }
            if (!enabled && wasActive)
            {
                ToneEngine.SelectPreferredOutput();
            }
        }
        catch (Exception ex)
        {
            Log.Failure("Enable output", ex);
        }
        changed0 = true;
        Refresh();
    }

    public static void SetExcluded(string id, bool excluded)
    {
        try
        {
            ToneEngine.SetDeviceExcluded(id, excluded);
            if (excluded && id == ActiveId)
            {
                ToneEngine.SelectPreferredOutput();
            }
            Refresh();
        }
        catch (Exception ex)
        {
            Log.Failure("Exclude output", ex);
        }
    }

    public static void Play(string id)
    {
        try
        {
            ToneEngine.SetOutput(id);
            Refresh();
        }
        catch (Exception ex)
        {
            Log.Failure("Set output", ex);
        }
    }

    public static void Forget(string id)
    {
        try
        {
            ToneEngine.ForgetDevice(id);
            CoreAudio.Forget(id);
            Refresh();
        }
        catch (Exception ex)
        {
            Log.Failure("Forget output", ex);
        }
    }

    /// <summary>Picks the next non-excluded output after the playing one (tray and hotkey).</summary>
    public static void NextOutput()
    {
        var usable = Outputs.Where(o => !o.IsExcluded && !IsDisabled(o)).ToList();
        if (usable.Count == 0)
        {
            return;
        }
        int i = usable.FindIndex(o => o.IsOutput);
        Play(usable[(i + 1) % usable.Count].Id);
    }

    public static string Glyph(DeviceInfo d)
    {
        string s = (d.FormFactor + " " + d.Name).ToLowerInvariant();
        if (s.Contains("headphone") || s.Contains("headset") || s.Contains("earbud") || s.Contains("buds"))
        {
            return "";
        }
        if (s.Contains("hdmi") || s.Contains("display") || s.Contains("monitor") || s.Contains("tv"))
        {
            return "";
        }
        return "";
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
