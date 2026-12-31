using System.Text.Json.Nodes;

namespace Tone.Core;

// Settings of the extra effects. Everything is off by default and belongs to a profile.

public enum PeqType { Peak, LowShelf, HighShelf, LowPass, HighPass, Notch }

public enum PeqChannel { Both, Left, Right }

public static class PeqLabels
{
    public static string Label(this PeqType t) => t switch
    {
        PeqType.LowShelf => "Low shelf", PeqType.HighShelf => "High shelf", PeqType.LowPass => "Low pass", PeqType.HighPass => "High pass", _ => t.ToString(),
    };
    public static bool UsesGain(this PeqType t) => t <= PeqType.HighShelf;
    public static string Label(this PeqChannel c) => c.ToString();
}

public sealed record PeqBand(
    PeqType Type = PeqType.Peak, float Freq = 1000f, float GainDb = 0f, float Q = 1f, PeqChannel Channel = PeqChannel.Both, bool On = true)
{
    public const float FreqMin = 20f, FreqMax = 20000f, GainMax = 15f, QMin = 0.1f, QMax = 10f;
    public PeqBand Clamped() => this with
    {
        Freq = Math.Clamp(Freq.Fin(1000f), FreqMin, FreqMax), GainDb = Math.Clamp(GainDb.Fin(0f), -GainMax, GainMax), Q = Math.Clamp(Q.Fin(1f), QMin, QMax),
    };
}

public sealed record ParametricConfig(bool On, EqList<PeqBand> Bands)
{
    public const int MaxBands = 32;
    public ParametricConfig() : this(false, EqList<PeqBand>.Empty) { }
    /// <summary>The <see cref="EqPresets"/> entry the bands came from, and the user's own bands kept meanwhile.</summary>
    public string? Preset { get; init; }
    public EqList<PeqBand>? Own { get; init; }
}

/// <summary>Seven-band compander; the gains are the engine's own dynamic-range factors, 0 leaves a band alone.</summary>
public sealed record CompanderConfig
{
    public const int BandCount = 7;
    public static readonly EqList<float> DefaultFreqs = [95f, 200f, 400f, 800f, 1600f, 3400f, 7500f];
    public const float TcMin = 0.06f, TcMax = 0.3f, GainMax = 1.2f;

    public bool On { get; init; }
    public float TimeConstant { get; init; } = 0.22f;
    /// <summary>0..4: very low to extreme.</summary>
    public int Granularity { get; init; } = 2;
    /// <summary>0..3: uniform, wavelet, undersampling, time domain.</summary>
    public int Resolution { get; init; }
    public EqList<float> Freqs { get; init; } = DefaultFreqs;
    public EqList<float> Gains { get; init; } = new float[BandCount].ToEqList();
}

public sealed record TubeConfig(bool On = false, float DriveDb = 2f) { public const float Min = -3f, Max = 12f; }

public sealed record VirtualBassConfig(bool On = false, /// <summary>0..100</summary>
    int Strength = 25, int CutoffHz = 85)
{
    public const int CutMin = 60, CutMax = 110;
}

/// <summary>Volume-aware equal-loudness compensation.</summary>
public sealed record DynLoudnessConfig(bool On = false, int ReferenceDb = 80, int Strength = 75) { public const int RefMin = 65, RefMax = 90; }

/// <summary>Uses the thresholds saved for the current output. A listening preference aid, not a medical test or a hearing aid.</summary>
public sealed record HearingConfig(bool On = false, int Strength = 50);

public enum SafetyMode { Monitor, Nudge, AutoGuard }

public static class SafetyModes
{
    public static string Label(this SafetyMode m) => m switch { SafetyMode.Nudge => "Remind me", SafetyMode.AutoGuard => "Auto guard", _ => "Monitor" };
}

/// <summary>Levels and doses are estimates from the digital signal and an assumed headphone loudness.</summary>
public sealed record EarSafetyConfig(
    bool On = false, SafetyMode Mode = SafetyMode.Nudge, bool SpikeGuard = true, int CeilingDba = 82,
    /// <summary>Assumed level at full scale and full volume.</summary>
    int MaxSplDb = 100, bool SkipSpeaker = true)
{
    public const int CeilMin = 65, CeilMax = 100, SplMin = 75, SplMax = 130;
}

/// <summary>One entry of the user's script stack.</summary>
public sealed record ScriptRef(string Id, bool On = true);

/// <summary>Depth surround, and up to MaxStack scripts that run after it in list order.</summary>
public sealed record LiveProgConfig
{
    public const string DepthId = "builtin:depthsurround.eel";
    public const int MaxStack = 3;

    public bool DepthOn { get; init; }
    public EqList<ScriptRef> Stack { get; init; } = EqList<ScriptRef>.Empty;
    /// <summary>The Scripts card's own switch; the entries keep theirs while it is off.</summary>
    public bool Master { get; init; } = true;
    /// <summary>Script id to the parameter values chosen for it.</summary>
    public EqMap<string, EqMap<string, float>> Values { get; init; } = EqMap<string, EqMap<string, float>>.Empty;

    public bool ScriptsOn => Master && Stack.Any(x => x.On);
    public bool Full => Stack.Count >= MaxStack;
    /// <summary>The ids of the user's scripts that run, in order.</summary>
    public IReadOnlyList<string> Active => Master ? Stack.Where(x => x.On).Select(x => x.Id).ToList() : [];

    /// <summary>What runs, by engine slot: 0 is Depth surround, the entry at position i has slot i + 1.</summary>
    public EqMap<int, string> Slots()
    {
        var m = new List<KeyValuePair<int, string>>();
        if (DepthOn) m.Add(new(0, DepthId));
        if (Master) for (var i = 0; i < Stack.Count; i++) if (Stack[i].On) m.Add(new(i + 1, Stack[i].Id));
        return new(m);
    }

    public LiveProgConfig Depth(bool want) => this with { DepthOn = want };
    /// <summary>Switching the card on with every entry off switches them all on.</summary>
    public LiveProgConfig Scripts(bool want) =>
        !want ? this with { Master = false } :
        Stack.All(x => !x.On) ? this with { Master = true, Stack = Stack.Select(x => x with { On = true }).ToEqList() } :
        this with { Master = true };
    /// <summary>A script added from the picker runs. The same one is not added twice, and the stack holds three.</summary>
    public LiveProgConfig Add(string id) =>
        id.Length == 0 || id == DepthId || Full || Stack.Any(x => x.Id == id) ? this : this with { Stack = Stack.Append(new ScriptRef(id)).ToEqList(), Master = true };
    public LiveProgConfig Remove(string id) => this with { Stack = Stack.Where(x => x.Id != id).ToEqList() };
    public LiveProgConfig Enable(string id, bool on) => this with { Stack = Stack.Select(x => x.Id == id ? x with { On = on } : x).ToEqList(), Master = Master || on };
    /// <summary>Moves an entry by some places, earlier when negative.</summary>
    public LiveProgConfig Move(string id, int by)
    {
        var from = -1;
        for (var i = 0; i < Stack.Count; i++) if (Stack[i].Id == id) { from = i; break; }
        var to = Math.Clamp(from + by, 0, Math.Max(Stack.Count - 1, 0));
        if (from < 0 || from == to) return this;
        var l = Stack.ToList();
        var x = l[from]; l.RemoveAt(from); l.Insert(to, x);
        return this with { Stack = l.ToEqList() };
    }
}

/// <summary>The engine's preset reverb instead of the adjustable one.</summary>
public sealed record ReverbEngineConfig(int Preset = 0, bool UseEngine = false);

public enum IrMode { Original, Trim, MinimumPhase }

public static class IrModes
{
    public static string Label(this IrMode m) => m switch { IrMode.Trim => "Trim silence", IrMode.MinimumPhase => "Minimum phase, trimmed", _ => "Original" };
}

public sealed record ConvolverOptions(IrMode Mode = IrMode.Original, bool Normalise = false);

public sealed record EffectsConfig
{
    /// <summary>Engine reverb presets (the engine's numbers) with their names.</summary>
    public static readonly IReadOnlyList<(int Id, string Name)> EngineReverbs =
    [
        (20, "Modern room"), (19, "Modern hall"), (0, "Default"), (1, "Small hall 1"), (2, "Small hall 2"), (4, "Medium hall"),
        (5, "Large hall"), (7, "Small room 1"), (8, "Small room 2"), (9, "Medium room"), (11, "Large room"),
        (15, "Plate high"), (16, "Plate low"), (17, "Long reverb 1"), (18, "Long reverb 2"),
    ];

    public ParametricConfig Parametric { get; init; } = new();
    public CompanderConfig Compander { get; init; } = new();
    public TubeConfig Tube { get; init; } = new();
    public VirtualBassConfig VirtualBass { get; init; } = new();
    public DynLoudnessConfig Loudness { get; init; } = new();
    public HearingConfig Hearing { get; init; } = new();
    public EarSafetyConfig EarSafety { get; init; } = new();
    public LiveProgConfig LiveProg { get; init; } = new();
    public ReverbEngineConfig Reverb { get; init; } = new();
    public ConvolverOptions Convolver { get; init; } = new();
}

public static class FxJson
{
    private static JsonNode D(float f) => JsonValue.Create((double)f);

    private static EqList<float> Floats(JsonArray? a, int n, EqList<float> d) =>
        a == null || a.Count != n ? d : Enumerable.Range(0, n).Select(i => ((float)(Json.AsDouble(a[i]) ?? d[i])).Fin(d[i])).ToEqList();

    public static JsonObject ToJson(EffectsConfig c)
    {
        var k = c.Compander; var s = c.EarSafety;
        var values = new JsonObject();
        foreach (var (id, m) in c.LiveProg.Values)
        {
            var v = new JsonObject();
            foreach (var (key, x) in m) v[key] = D(x);
            values[id] = v;
        }
        var o = new JsonObject
        {
            ["peq"] = new JsonObject { ["on"] = c.Parametric.On, ["bands"] = Bands(c.Parametric.Bands) },
            ["comp"] = new JsonObject { ["on"] = k.On, ["tc"] = D(k.TimeConstant), ["gran"] = k.Granularity, ["res"] = k.Resolution, ["freqs"] = Json.Array(k.Freqs), ["gains"] = Json.Array(k.Gains) },
            ["tube"] = new JsonObject { ["on"] = c.Tube.On, ["drive"] = D(c.Tube.DriveDb) },
            ["vbass"] = new JsonObject { ["on"] = c.VirtualBass.On, ["strength"] = c.VirtualBass.Strength, ["cutoff"] = c.VirtualBass.CutoffHz },
            ["loud"] = new JsonObject { ["on"] = c.Loudness.On, ["ref"] = c.Loudness.ReferenceDb, ["strength"] = c.Loudness.Strength },
            ["hearing"] = new JsonObject { ["on"] = c.Hearing.On, ["strength"] = c.Hearing.Strength },
            ["safety"] = new JsonObject { ["on"] = s.On, ["mode"] = J.Name(s.Mode), ["spike"] = s.SpikeGuard, ["ceil"] = s.CeilingDba, ["spl"] = s.MaxSplDb, ["skipSpeaker"] = s.SkipSpeaker },
            ["liveprog"] = new JsonObject
            {
                ["depth"] = c.LiveProg.DepthOn, ["master"] = c.LiveProg.Master,
                ["stack"] = Json.Array(c.LiveProg.Stack.Select(x => (JsonNode)new JsonObject { ["id"] = x.Id, ["on"] = x.On })),
                ["values"] = values,
            },
            ["reverb"] = new JsonObject { ["engine"] = c.Reverb.UseEngine, ["preset"] = c.Reverb.Preset },
            ["ir"] = new JsonObject { ["mode"] = J.Name(c.Convolver.Mode), ["norm"] = c.Convolver.Normalise },
        };
        if (c.Parametric.Preset is { } preset)
        {
            o["peq"]!["preset"] = preset;
            o["peq"]!["own"] = Bands(c.Parametric.Own ?? EqList<PeqBand>.Empty);
        }
        return o;
    }

    private static JsonArray Bands(EqList<PeqBand> bands) => Json.Array(bands.Select(b => (JsonNode)new JsonObject
    {
        ["type"] = J.Name(b.Type), ["f"] = D(b.Freq), ["g"] = D(b.GainDb), ["q"] = D(b.Q), ["ch"] = J.Name(b.Channel), ["on"] = b.On,
    }));

    private static EqList<PeqBand> Bands(JsonArray? a) =>
        a == null ? EqList<PeqBand>.Empty : a.Take(ParametricConfig.MaxBands).Select(n => n as JsonObject ?? new JsonObject()).Select(b =>
            new PeqBand(J.EnumOr(b.OptString("type"), PeqType.Peak), b.OptFloat("f", 1000), b.OptFloat("g", 0), b.OptFloat("q", 1),
                J.EnumOr(b.OptString("ch"), PeqChannel.Both), b.OptBoolean("on", true)).Clamped()).ToEqList();

    private static LiveProgConfig LiveProg(JsonObject l, EqMap<string, EqMap<string, float>> values)
    {
        if (l.OptArray("stack") is { } a)
        {
            var c = new LiveProgConfig { DepthOn = l.OptBoolean("depth", false), Values = values };
            foreach (var n in a)
            {
                if (n is not JsonObject e) continue;
                var id = e.OptString("id");
                c = c.Add(id).Enable(id, e.OptBoolean("on", false));
            }
            return c with { Master = l.OptBoolean("master", true) };
        }
        // 0.3.2: one slot, holding either Depth surround or the chosen script
        var on = l.OptBoolean("on", false);
        var script = l.OptString("script");
        var depth = on && script == LiveProgConfig.DepthId;
        var picked = l.OptString("picked");
        if (picked.Length == 0) picked = script;
        if (picked == LiveProgConfig.DepthId) picked = "";
        EqList<ScriptRef> stack = picked.Length == 0 ? [] : [new ScriptRef(picked, on && script == picked)];
        return new LiveProgConfig { DepthOn = depth, Stack = stack, Values = values };
    }

    public static EffectsConfig FromJson(JsonObject? o)
    {
        if (o == null) return new EffectsConfig();
        JsonObject Sub(string k) => o.OptObject(k) ?? new JsonObject();

        var p = Sub("peq");
        var bands = Bands(p.OptArray("bands"));
        var named = p.OptString("preset");
        var own = EqPresets.Find(named) == null ? null : Bands(p.OptArray("own"));

        var co = Sub("comp");
        var comp = new CompanderConfig
        {
            On = co.OptBoolean("on", false),
            TimeConstant = Math.Clamp(co.OptFloat("tc", .22).Fin(.22f), CompanderConfig.TcMin, CompanderConfig.TcMax),
            Granularity = Math.Clamp(co.OptInt("gran", 2), 0, 4), Resolution = Math.Clamp(co.OptInt("res", 0), 0, 3),
            Freqs = Floats(co.OptArray("freqs"), CompanderConfig.BandCount, CompanderConfig.DefaultFreqs),
            Gains = Floats(co.OptArray("gains"), CompanderConfig.BandCount, new float[CompanderConfig.BandCount].ToEqList())
                .Select(g => Math.Clamp(g, -CompanderConfig.GainMax, CompanderConfig.GainMax)).ToEqList(),
        };
        var tu = Sub("tube");
        var vb = Sub("vbass");
        var lo = Sub("loud");
        var he = Sub("hearing");
        var sa = Sub("safety");
        var li = Sub("liveprog");
        var values = new List<KeyValuePair<string, EqMap<string, float>>>();
        if (li.OptObject("values") is { } v)
            foreach (var (id, n) in v)
                if (n is JsonObject m)
                    values.Add(new(id, new EqMap<string, float>(m.Select(x => new KeyValuePair<string, float>(x.Key, ((float)(Json.AsDouble(x.Value) ?? 0.0)).Fin(0f))))));
        var rv = Sub("reverb");
        var preset = rv.OptInt("preset", 0);
        var ir = Sub("ir");
        return new EffectsConfig
        {
            Parametric = new ParametricConfig(p.OptBoolean("on", false), bands) { Preset = own == null ? null : named, Own = own },
            Compander = comp,
            Tube = new TubeConfig(tu.OptBoolean("on", false), Math.Clamp(tu.OptFloat("drive", 2).Fin(2f), TubeConfig.Min, TubeConfig.Max)),
            VirtualBass = new VirtualBassConfig(vb.OptBoolean("on", false), Math.Clamp(vb.OptInt("strength", 25), 0, 100),
                Math.Clamp(vb.OptInt("cutoff", 85), VirtualBassConfig.CutMin, VirtualBassConfig.CutMax)),
            Loudness = new DynLoudnessConfig(lo.OptBoolean("on", false), Math.Clamp(lo.OptInt("ref", 80), DynLoudnessConfig.RefMin, DynLoudnessConfig.RefMax),
                Math.Clamp(lo.OptInt("strength", 75), 0, 100)),
            Hearing = new HearingConfig(he.OptBoolean("on", false), Math.Clamp(he.OptInt("strength", 50), 0, 100)),
            EarSafety = new EarSafetyConfig(sa.OptBoolean("on", false), J.EnumOr(sa.OptString("mode"), SafetyMode.Nudge), sa.OptBoolean("spike", true),
                Math.Clamp(sa.OptInt("ceil", 82), EarSafetyConfig.CeilMin, EarSafetyConfig.CeilMax),
                Math.Clamp(sa.OptInt("spl", 100), EarSafetyConfig.SplMin, EarSafetyConfig.SplMax), sa.OptBoolean("skipSpeaker", true)),
            LiveProg = LiveProg(li, new(values)),
            Reverb = new ReverbEngineConfig(EffectsConfig.EngineReverbs.Any(x => x.Id == preset) ? preset : 0, rv.OptBoolean("engine", false)),
            Convolver = new ConvolverOptions(J.EnumOr(ir.OptString("mode"), IrMode.Original), ir.OptBoolean("norm", false)),
        };
    }
}
