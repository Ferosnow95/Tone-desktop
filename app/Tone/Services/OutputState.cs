using Microsoft.UI.Dispatching;
using Tone.Audio;
using Tone.Diagnostics;
using Tone.Engine;

namespace Tone.Services;

/// <summary>
/// Shared app state: the connected outputs in priority order, which one is selected in the Outputs
/// column, which one is playing, and each output's effect chain. Pages read from here; the engine only
/// ever runs the chain of the output that is playing.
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

    /// <summary>AutoEQ preamp of the playing chain, combined with the auto-headroom trim in the output gain.</summary>
    public static float PreampDb { get; private set; }

    public static bool IsDisabled(DeviceInfo d) => DisabledIds.Contains(d.Id);

    /// <summary>The output that played before the last switch (for Undo on Overview).</summary>
    public static string? PreviousActiveId { get; private set; }

    public static DateTime? LastSwitch { get; private set; }

    public static string NameOf(string? id) =>
        AllDevices.FirstOrDefault(d => d.Id == id) is { } d ? ShortName(d) : "";

    public static string? ActiveId => Outputs.FirstOrDefault(d => d.IsOutput)?.Id;

    public static DeviceInfo? Selected => Outputs.FirstOrDefault(d => d.Id == SelectedId);

    public static DeviceInfo? Active => Outputs.FirstOrDefault(d => d.IsOutput);

    /// <summary>The device list or the playing output changed.</summary>
    public static event Action? DevicesChanged;

    /// <summary>A different output was selected in the column.</summary>
    public static event Action? SelectionChanged;

    /// <summary>The selected output's chain changed (from any page).</summary>
    public static event Action? ProfileChanged;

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
                ApplyActive();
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

    /// <summary>The stored profile for an output (created on first use). It may be linked to the global chain.</summary>
    public static OutputProfile StoredProfile(string? id)
    {
        if (id == null)
        {
            return Settings.Current.Global;
        }
        if (!Settings.Current.Outputs.TryGetValue(id, out var p))
        {
            p = new OutputProfile { LinkGlobal = true };
            Settings.Current.Outputs[id] = p;
        }
        return p;
    }

    /// <summary>The chain that actually runs for an output: its own, or the global one when linked.</summary>
    public static OutputProfile EffectiveProfile(string? id)
    {
        var p = StoredProfile(id);
        return p.LinkGlobal ? Settings.Current.Global : p;
    }

    /// <summary>Call after editing <see cref="EffectiveProfile"/> of the selected output.</summary>
    public static void ProfileEdited(string? id)
    {
        Settings.Save();
        bool runs = id == ActiveId || (EffectiveProfile(id) == Settings.Current.Global && EffectiveProfile(ActiveId) == Settings.Current.Global);
        if (runs)
        {
            ApplyActive();
        }
        ProfileChanged?.Invoke();
    }

    /// <summary>Pushes the playing output's chain to the engine.</summary>
    public static void ApplyActive()
    {
        if (!ToneEngine.IsAvailable)
        {
            return;
        }
        ApplyProfile(EffectiveProfile(ActiveId));
    }

    /// <summary>Loads a chain into the engine (used for the playing output, and briefly to save presets).</summary>
    public static void ApplyProfile(OutputProfile p)
    {
        try
        {
            for (int i = 0; i < ToneEngine.EffectCount; i++)
            {
                ToneEngine.SetEffect(i, p.EffectOn[i] ? Math.Clamp(p.Effects[i], 0, 10) : 0f);
            }
            if (ToneEngine.GetEqBandCount() != p.BandCount)
            {
                ToneEngine.SetEqBandCount(p.BandCount);
            }
            var freqs = BandFrequencies();
            if (p.EqGains.Length != p.BandCount)
            {
                p.EqGains = Eq.CurveGains(p.Curve == "Custom" ? "Flat" : p.Curve, freqs);
            }
            var gains = Eq.EngineGains(p, freqs);
            for (int i = 0; i < gains.Length; i++)
            {
                ToneEngine.SetEqBandGain(i, gains[i]);
            }
            ToneEngine.SetBalance(p.Balance);
            PreampDb = p.AutoEqOn && p.AutoEqCorrection != null ? Math.Clamp(p.AutoEqPreamp, -20f, 0f) : 0f;
            ToneEngine.SetMasterGain(PreampDb + Headroom.TrimDb);
            for (int i = 0; i < Engine.NativeMethods.PostCount && i < p.PostOn.Length; i++)
            {
                float[] prm = i < p.PostParams.Length ? p.PostParams[i] : OutputProfile.PostDefaults()[i];
                bool on = p.PostOn[i];
                if (i == 4)
                {
                    // The limiter always sits last; its ceiling follows Monitor's setting.
                    prm = [Math.Min(0f, Settings.Current.LimiterCeiling), prm.Length > 1 ? prm[1] : 80f];
                }
                ToneEngine.SetPostEffect(i, on, prm);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Apply chain", ex);
        }
    }

    public static float[] BandFrequencies()
    {
        try
        {
            int n = ToneEngine.GetEqBandCount();
            var f = new float[n];
            for (int i = 0; i < n; i++)
            {
                f[i] = ToneEngine.GetEqBandFrequency(i);
            }
            return f;
        }
        catch (Exception)
        {
            return [];
        }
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
            Log.Error("Reorder outputs", ex);
        }
    }

    /// <summary>Enables or disables an endpoint in Windows (outputs and inputs).</summary>
    public static void SetEnabled(string id, bool enabled)
    {
        bool wasActive = Endpoints.SameId(id, ActiveId ?? "");
        if (!Endpoints.SetEnabled(id, enabled))
        {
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
            Log.Error("Enable output", ex);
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
            Log.Error("Exclude output", ex);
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
            Log.Error("Set output", ex);
        }
    }

    public static void Forget(string id)
    {
        try
        {
            ToneEngine.ForgetDevice(id);
            Settings.Current.Outputs.Remove(id);
            Settings.Save();
            CoreAudio.Forget(id);
            Refresh();
        }
        catch (Exception ex)
        {
            Log.Error("Forget output", ex);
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
