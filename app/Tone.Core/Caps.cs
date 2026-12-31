namespace Tone.Core;

public enum PreDelayMode { ReverbDelay, ReflectionsDelay, None }

public sealed record ParamCap(bool Supported, int Min, int Max);

public sealed record ReverbDef(int Idx, string Name, int Size, int DocMin, int DocMax, int Nominal);

/// <summary>Ranges the reverb, virtualizer, loudness and dynamics stages accept. Fixed here: everything is supported.</summary>
public sealed record DeviceCaps(
    string Fingerprint, bool Probed, IReadOnlyDictionary<int, ParamCap> Reverb,
    int VirtMin, int VirtMax, int LoudMinMb, int LoudMaxMb, float DpMinDb, float DpMaxDb)
{
    public static readonly ReverbDef[] Defs =
    [
        new(0, "roomLevel", 2, -9000, 0, -600), new(1, "roomHF", 2, -9000, 0, -200), new(2, "decayTime", 4, 100, 20000, 1000),
        new(3, "decayHFRatio", 2, 100, 2000, 1000), new(4, "reflectionsLevel", 2, -9000, 1000, -1000),
        new(5, "reflectionsDelay", 4, 0, 300, 20), new(6, "reverbLevel", 2, -9000, 2000, -1000),
        new(7, "reverbDelay", 4, 0, 100, 20), new(8, "diffusion", 2, 0, 1000, 500), new(9, "density", 2, 0, 1000, 500),
    ];
    /// <summary>Documented ranges, with the reverb's decay ceiling of 7000 ms.</summary>
    public static readonly DeviceCaps Full = new("builtin", false,
        Defs.ToDictionary(d => d.Idx, d => new ParamCap(true, d.DocMin, d.Idx == 2 ? 7000 : d.DocMax)),
        0, 1000, -3000, 3000, -60f, 30f);
    public static DeviceCaps Current() => Full;

    private ParamCap Cap(int i) => Reverb.TryGetValue(i, out var c) ? c : Full.Reverb[i];
    private bool Usable(int i) => Cap(i) is var c && c.Supported && c.Max > c.Min;
    public bool Supported(int i) => Usable(i);
    public int Min(int i) => Cap(i).Min;
    public int Max(int i) => Cap(i).Max;
    public int DecayMax => Math.Max(Cap(2).Max, ReverbMath.MinDecayMs + 1);
    public PreDelayMode PreDelayMode =>
        Usable(7) && Cap(7).Max >= 20 ? PreDelayMode.ReverbDelay :
        Usable(5) && Cap(5).Max >= 20 ? PreDelayMode.ReflectionsDelay : PreDelayMode.None;
    public int Clamp(int i, int v) => Math.Clamp(v, Cap(i).Min, Math.Max(Cap(i).Min, Cap(i).Max));
}

/// <summary>Virtualizer modes refused on a given output.</summary>
public static class VirtSupport
{
    private static readonly HashSet<string> Set = [];
    public static string Key(string mode, string route) => $"{mode}@{route}";
    public static bool Refused(string mode, string route) { lock (Set) return Set.Contains(Key(mode, route)); }
    public static bool Refuse(string mode, string route) { lock (Set) return Set.Add(Key(mode, route)); }
    public static void Clear() { lock (Set) Set.Clear(); }
}

public sealed record RouteInfo(DeviceClass Cls, string Kind, string Name, string Address = "")
{
    /// <summary>Stable id of the output: the address when there is one, else the name.</summary>
    public string Key => $"{Kind}:{(string.IsNullOrWhiteSpace(Address) ? Name : Address)}";
    public static readonly RouteInfo Unknown = new(DeviceClass.Speaker, "speaker", "Speaker");
}
