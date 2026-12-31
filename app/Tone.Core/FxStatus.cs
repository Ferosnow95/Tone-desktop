namespace Tone.Core;

public enum FxId { Parametric, Ddc, Compander, Tube, VirtualBass, DynLoudness, Hearing, EarSafety, LiveProg, EngineReverb, Convolver, Engine }

public static class FxIds
{
    public static string Label(this FxId id) => id switch
    {
        FxId.Parametric => "Parametric EQ", FxId.Ddc => "DDC", FxId.Compander => "Compander", FxId.Tube => "Vacuum tube",
        FxId.VirtualBass => "Virtual bass", FxId.DynLoudness => "Dynamic loudness", FxId.Hearing => "Hearing match",
        FxId.EarSafety => "Ear safety", FxId.LiveProg => "LiveProg", FxId.EngineReverb => "Engine reverb",
        FxId.Convolver => "Convolver", _ => "Capture engine",
    };
}

public abstract record FxState
{
    public sealed record OkState : FxState;
    public static readonly FxState Ok = new OkState();
    public sealed record Unavailable(string Why) : FxState;
    public sealed record Failed(string Error) : FxState;
}

/// <summary>What the engine last reported per effect. Written off the audio thread.</summary>
public sealed class FxStatusStore
{
    private readonly object _lock = new();
    private readonly Dictionary<FxId, FxState> _flow = [];
    private readonly Dictionary<string, FxState> _scripts = [];
    private readonly Dictionary<string, (int Key, string Why)> _blockedScripts = [];
    private readonly Dictionary<FxId, (int Key, string Why)> _blocked = [];

    public event Action? Changed;

    public IReadOnlyDictionary<FxId, FxState> Flow { get { lock (_lock) return new Dictionary<FxId, FxState>(_flow); } }
    /// <summary>The same for each script, by its id: several share the one engine slot kind.</summary>
    public IReadOnlyDictionary<string, FxState> Scripts { get { lock (_lock) return new Dictionary<string, FxState>(_scripts); } }

    public void BlockScript(string id, int key, string why) { lock (_lock) _blockedScripts[id] = (key, why); }
    public string? BlockedScript(string id, int key) { lock (_lock) return _blockedScripts.TryGetValue(id, out var v) && v.Key == key ? v.Why : null; }
    /// <summary>Settings that failed (a script text, a .vdc) and are not retried until they change.</summary>
    public void Block(FxId id, int key, string why) { lock (_lock) _blocked[id] = (key, why); }
    public string? BlockedReason(FxId id, int key) { lock (_lock) return _blocked.TryGetValue(id, out var v) && v.Key == key ? v.Why : null; }
    public void Unblock() { lock (_lock) { _blocked.Clear(); _blockedScripts.Clear(); } }

    public void SetScript(string id, FxState? state) => Put(_scripts, id, state, $"{FxId.LiveProg.Label()} {id[(id.IndexOf(':') + 1)..]}");
    public void Set(FxId id, FxState? state) => Put(_flow, id, state, id.Label());

    private void Put<TK>(Dictionary<TK, FxState> d, TK key, FxState? state, string name) where TK : notnull
    {
        lock (_lock)
        {
            if (d.GetValueOrDefault(key) == state) return;
            if (state == null) d.Remove(key); else d[key] = state;
        }
        Changed?.Invoke();
        if (state is FxState.Unavailable u) ReassertLog.Add("effect", null, null, $"{name}: unavailable", u.Why);
        else if (state is FxState.Failed f) ReassertLog.Add("effect", null, null, $"{name}: failed", f.Error);
    }

    public void Clear() { lock (_lock) { _flow.Clear(); _scripts.Clear(); } Changed?.Invoke(); }
}

public static class FxStatus
{
    public static FxStatusStore Shared { get; } = new();
}
