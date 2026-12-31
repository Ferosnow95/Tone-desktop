namespace Tone.Core;

/// <summary>User-facing reverb controls, each 0..1.</summary>
public sealed record ReverbControls(float Size, float Decay, float Wet, float PreDelay, float Damping, float Density);

/// <summary>Full reverb settings in millibels, ms and permille, already clamped. Indices in <see cref="Unsupported"/> are never written.</summary>
public sealed record ReverbParams(
    int RoomMb, int RoomHfMb, int DecayMs, int DecayHfRatio, int ReflectionsMb, int ReflectionsDelayMs,
    int ReverbMb, int ReverbDelayMs, int Diffusion, int Density, EqList<int>? UnsupportedList = null)
{
    public EqList<int> Unsupported => UnsupportedList ?? EqList<int>.Empty;
}

/// <summary>Decay values are for the default decay ceiling of 7000 ms.</summary>
public enum RoomPreset { Studio, SmallRoom, Hall, LargeHall, Cathedral, Plate }

public static class RoomPresets
{
    public static string Label(this RoomPreset r) => r switch
    {
        RoomPreset.Studio => "Studio", RoomPreset.SmallRoom => "Small room", RoomPreset.Hall => "Hall",
        RoomPreset.LargeHall => "Large hall", RoomPreset.Cathedral => "Cathedral", _ => "Plate",
    };
    private static readonly ReverbControls[] All =
    [
        new(.25f, .40f, .45f, .10f, .50f, .80f), new(.15f, .28f, .40f, .05f, .60f, .70f), new(.60f, .64f, .70f, .35f, .40f, .90f),
        new(.80f, .72f, .75f, .55f, .35f, 1.0f), new(1.0f, .80f, .85f, .80f, .25f, 1.0f), new(.45f, .59f, .65f, .0f, .05f, 1.0f),
    ];
    public static ReverbControls Controls(this RoomPreset r) => All[(int)r];
}

public static class ReverbMath
{
    public const int OffMb = -9000;
    public const int MinDecayMs = 300;

    /// <summary>Decay slider on a log scale from 0.3 s to the maximum.</summary>
    public static int DecayBaseMs(float decay, int maxMs = 7000) =>
        J.Round(MinDecayMs * Math.Pow(maxMs / (double)MinDecayMs, Math.Clamp(decay, 0f, 1f)));

    /// <summary>Size scales decay by 0.6 to 1.6 (about 1.0 in the middle).</summary>
    public static double SizeFactor(float size) => 0.6 * Math.Pow(8.0 / 3.0, Math.Clamp(size, 0f, 1f));

    public static int EffectiveDecayMs(ReverbControls c, DeviceCaps? caps = null)
    {
        caps ??= DeviceCaps.Current();
        return Math.Clamp(J.Round(DecayBaseMs(c.Decay, caps.DecayMax) * SizeFactor(c.Size)), MinDecayMs, caps.DecayMax);
    }

    /// <summary>Wet 0..1 to reverb level in millibels: the whole accepted range up to 0 (no boost), floor at 0.</summary>
    public static int WetMb(float wet, DeviceCaps? caps = null)
    {
        caps ??= DeviceCaps.Current();
        if (wet <= 0.005f) return OffMb;
        var lo = Math.Max(-6000, caps.Min(6));
        var hi = Math.Max(Math.Min(0, caps.Max(6)), lo);
        return J.Round(lo + (hi - lo) * Math.Clamp(wet, 0f, 1f));
    }
    /// <summary>A small trim on the room level as the wet level rises, so the total stays balanced.</summary>
    public static int RoomMb(float wet) => -J.Round(400 * Math.Clamp(wet, 0f, 1f));
    public static float WetDb(float wet) => WetMb(wet) / 100f;

    /// <summary>Longest pre-delay through the delay that is supported; 0 when none.</summary>
    public static int PreDelayMaxMs(DeviceCaps? caps = null)
    {
        caps ??= DeviceCaps.Current();
        var m = caps.PreDelayMode switch { PreDelayMode.ReverbDelay => caps.Max(7), PreDelayMode.ReflectionsDelay => caps.Max(5), _ => 0 };
        return Math.Min(m, 100);
    }

    public static ReverbParams ToParams(ReverbControls c, float amount, DeviceCaps? caps = null)
    {
        caps ??= DeviceCaps.Current();
        var wet = Math.Clamp(c.Wet * amount, 0f, 1f);
        var size = Math.Clamp(c.Size, 0f, 1f);
        var damp = Math.Clamp(c.Damping, 0f, 1f);
        var dens = Math.Clamp(c.Density, 0f, 1f);
        var preMs = J.Round(Math.Clamp(c.PreDelay, 0f, 1f) * PreDelayMaxMs(caps));
        var uns = new SortedSet<int>();
        for (var i = 0; i <= 9; i++) if (!caps.Supported(i)) uns.Add(i);
        var sizeDelay = J.Round(5 + 60 * size);
        int reflDelay, revDelay = 0;
        switch (caps.PreDelayMode)
        {
            case PreDelayMode.ReverbDelay: revDelay = caps.Clamp(7, preMs); reflDelay = caps.Clamp(5, sizeDelay); break;
            case PreDelayMode.ReflectionsDelay: uns.Add(7); reflDelay = caps.Clamp(5, sizeDelay + preMs); break;
            default: uns.Add(7); reflDelay = caps.Clamp(5, sizeDelay); break;
        }
        var diffusion = J.Round(1000 * (0.25 + 0.75 * size) * (0.4 + 0.6 * dens));
        var density = J.Round(1000 * (0.30 + 0.70 * size) * (0.4 + 0.6 * dens));
        return new ReverbParams(
            caps.Clamp(0, RoomMb(wet)),
            caps.Clamp(1, -J.Round(damp * 3000 + size * 1500)),
            caps.Clamp(2, EffectiveDecayMs(c, caps)),
            caps.Clamp(3, J.Round(1000 * (1.3f - 0.8f * damp - 0.25f * size))),
            caps.Clamp(4, -J.Round(600 + 900 * size)),
            reflDelay, caps.Clamp(6, WetMb(wet, caps)), revDelay,
            caps.Clamp(8, diffusion), caps.Clamp(9, density), uns.ToEqList());
    }

    public static bool InRange(ReverbParams p) =>
        p.RoomMb is >= -9000 and <= 0 && p.RoomHfMb is >= -9000 and <= 0 && p.DecayMs is >= 100 and <= 20000 && p.DecayHfRatio is >= 100 and <= 2000 &&
        p.ReflectionsMb is >= -9000 and <= 1000 && p.ReflectionsDelayMs is >= 0 and <= 300 && p.ReverbMb is >= -9000 and <= 2000 &&
        p.ReverbDelayMs is >= 0 and <= 100 && p.Diffusion is >= 0 and <= 1000 && p.Density is >= 0 and <= 1000;

    public static string SizeLabel(float size) => size < .2f ? "Tiny" : size < .4f ? "Small" : size < .65f ? "Medium" : size < .85f ? "Large" : "Huge";
}

/// <summary>Auto follows the output: headphones are binaural, the speaker is transaural.</summary>
public enum VirtMode { Auto, Headphones, Speaker, Off }

public sealed record VirtParams(bool Binaural, int Strength, bool Auto = false, string RouteKey = "");

public static class VirtMath
{
    public static VirtParams? ToParams(VirtMode mode, float strength, float amount, DeviceCaps? caps = null,
        DeviceClass cls = DeviceClass.Headphones, string routeKey = "")
    {
        caps ??= DeviceCaps.Current();
        if (mode == VirtMode.Off) return null;
        var s = Math.Clamp(J.Round(Math.Clamp(strength, 0f, 1f) * Math.Clamp(amount, 0f, 1f) * 1000), caps.VirtMin, caps.VirtMax);
        if (s <= 0) return null;
        var binaural = mode switch { VirtMode.Auto => cls == DeviceClass.Headphones, VirtMode.Headphones => true, _ => false };
        return new VirtParams(binaural, s, VirtSupport.Refused(binaural ? "BINAURAL" : "TRANSAURAL", routeKey), routeKey);
    }
}

public sealed record SpacePreset(string Id, string Label, RoomPreset Room, ReverbControls Controls, VirtMode VirtMode, float VirtStrength, int Amount);

public sealed record SpaceConfig(
    RoomPreset Room, ReverbControls Controls, VirtMode VirtMode, float VirtStrength, int Amount, string? PresetId)
{
    public static readonly IReadOnlyList<SpacePreset> Presets =
    [
        new("intimate", "Intimate", RoomPreset.SmallRoom, RoomPreset.SmallRoom.Controls() with { Wet = .5f }, VirtMode.Auto, .4f, 40),
        new("studio", "Studio", RoomPreset.Studio, RoomPreset.Studio.Controls(), VirtMode.Auto, .55f, 55),
        new("concert", "Concert hall", RoomPreset.Hall, RoomPreset.Hall.Controls(), VirtMode.Auto, .85f, 68),
        new("open", "Open air", RoomPreset.LargeHall, new(.9f, .32f, .30f, .60f, .70f, .50f), VirtMode.Auto, 1.0f, 50),
    ];
    public SpaceConfig() : this(RoomPreset.Hall, RoomPreset.Hall.Controls(), VirtMode.Auto, .85f, 68, "concert") { }
    public string PresetLabel => Presets.FirstOrDefault(p => p.Id == PresetId)?.Label ?? "Custom";
    public SpaceConfig WithPreset(SpacePreset p) => new(p.Room, p.Controls, VirtMode, p.VirtStrength, p.Amount, p.Id);
    public SpaceConfig Custom() => this with { PresetId = null };
}

public enum EqShape { V, U, Flat, Custom }

public sealed record ToneConfig
{
    public EqShape Shape { get; init; } = EqShape.V;
    public EqShape Base { get; init; } = EqShape.V;
    public int Depth { get; init; } = 60;
    public EqList<float> Gains { get; init; } = EqMath.ShapeGains(EqShape.V, 60);
    public int Bass { get; init; } = 40;
    public int Loudness { get; init; } = 30;
    public bool Limiter { get; init; } = true;
    /// <summary>Corner of the bass shelf in Hz.</summary>
    public int BassFreq { get; init; } = Layers.BassFreqDefault;
    public TargetCurve Target { get; init; } = TargetCurve.Off;
    /// <summary>Bass and treble tilt in dB, -6..6.</summary>
    public float BassTilt { get; init; }
    public float TrebleTilt { get; init; }
    /// <summary>-100 (left) to 100 (right).</summary>
    public int Balance { get; init; }
    public DdcData? Ddc { get; init; }
    public int Warmth { get; init; }
    public int DynBass { get; init; }
    public int Dynamics { get; init; }
    public bool Night { get; init; }
    /// <summary>The custom curve as it was drawn and how much of it <see cref="Gains"/> holds (Windows' Depth on a custom curve).</summary>
    public EqList<float>? Drawn { get; init; }
    public int DrawnDepth { get; init; } = 100;

    // anything else that sets the gains leaves these behind, and then what is there counts as drawn
    private bool Scaled => Drawn != null && Drawn.Count == Gains.Count && EqMath.Scale(Drawn, DrawnDepth).Equals(Gains);
    public EqList<float> DrawnCurve => Scaled ? Drawn! : Gains;
    /// <summary>What the Depth slider shows.</summary>
    public int ShownDepth => Shape != EqShape.Custom ? Depth : Scaled ? DrawnDepth : 100;
    /// <summary>Depth has nothing to scale on a flat curve.</summary>
    public bool HasDepth => Shape switch { EqShape.Flat => false, EqShape.Custom => DrawnCurve.Any(g => g != 0f), _ => true };

    public ToneConfig WithDepth(int depth) => Shape switch
    {
        EqShape.Flat => this,
        EqShape.Custom => this with { Drawn = DrawnCurve, DrawnDepth = depth, Gains = EqMath.Scale(DrawnCurve, depth) },
        _ => this with { Depth = depth, Base = Shape, Gains = EqMath.ShapeGains(Shape, depth) },
    };
}

public sealed record Seg(float C1x, float C1y, float C2x, float C2y, float X, float Y);

public static class EqMath
{
    public static readonly float[] Freqs = [32f, 64f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f];
    public static readonly string[] Labels = ["32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"];
    public const float MaxDb = 12f;
    private static readonly float[] V = [6f, 5f, 3.5f, 1.5f, 0f, -.5f, 0f, 1.8f, 4f, 6f];
    private static readonly float[] U = [5f, 3f, 1f, -1f, -2f, -2f, -1f, 1f, 3f, 5f];

    public static EqList<float> ShapeGains(EqShape shape, int depth)
    {
        var b = shape switch { EqShape.V => V, EqShape.U => U, _ => new float[10] };
        return Scale(b, depth);
    }

    public static EqList<float> Scale(IReadOnlyList<float> b, int depth)
    {
        var d = Math.Clamp(depth, 0, 100) / 100f;
        return b.Select(x => J.Round(x * d * 10) / 10f).ToEqList();
    }

    /// <summary>Snap to 0.5 dB and clamp to +-12 dB.</summary>
    public static float ClampGain(float g) => Math.Clamp(J.Round(g * 2) / 2f, -MaxDb, MaxDb);

    public static float GainToY(float g, float h, float pad) => h / 2f - g / MaxDb * (h / 2f - pad);
    public static float YToGain(float y, float h, float pad) =>
        ClampGain((h / 2f - Math.Clamp(y, pad, h - pad)) / (h / 2f - pad) * MaxDb);

    /// <summary>Catmull-Rom spline through the points as cubic Beziers (tension 1/6, end points duplicated).</summary>
    public static List<Seg> CatmullRom(float[] xs, float[] ys)
    {
        var n = xs.Length;
        var r = new List<Seg>();
        for (var i = 0; i < n - 1; i++)
        {
            int a = Math.Max(i - 1, 0), d = Math.Min(i + 2, n - 1);
            r.Add(new Seg(
                xs[i] + (xs[i + 1] - xs[a]) / 6f, ys[i] + (ys[i + 1] - ys[a]) / 6f,
                xs[i + 1] - (xs[d] - xs[i]) / 6f, ys[i + 1] - (ys[d] - ys[i]) / 6f,
                xs[i + 1], ys[i + 1]));
        }
        return r;
    }

    public static float BassDb(int v) => Math.Clamp(v, 0, 100) / 10f;
    public static float LoudnessDb(int v) => Math.Clamp(v, 0, 100) / 10f;
    public static int LoudnessMb(int v) => J.Round(LoudnessDb(v) * 100);

    /// <summary>Low shelf response (first order) evaluated at a band centre.</summary>
    public static float ShelfDb(float freq, float boostDb, float corner = 120f) => boostDb / (1f + freq / corner * (freq / corner));

    public static float[] BandEdges() => Enumerable.Range(0, 10).Select(i => i == 9 ? 20000f : J.Sqrt(Freqs[i] * Freqs[i + 1])).ToArray();

    public static float[] Combined(IReadOnlyList<float> gains, float bassDb, float lo = -15f, float hi = 15f) =>
        Enumerable.Range(0, 10).Select(i => Math.Clamp(gains[i] + ShelfDb(Freqs[i], bassDb), lo, hi)).ToArray();

    public static float PreampDb(float[] combined, bool limiter) => limiter ? 0f : -0.5f * Math.Max(0f, combined.Max());

    public static string ShapeName(ToneConfig t) => t.Shape switch { EqShape.V => "V-curve", EqShape.U => "U-curve", EqShape.Flat => "Flat", _ => "Custom" };
}

public enum DeviceClass { Headphones, Speaker }

public enum Toggle { Space, Tone, Reverb, Virtualizer, Eq, Bass, Loudness, Limiter, Autoeq, Ddc, Comp, Dynbass, Warmth }

public static class Labels
{
    public static string Label(this DeviceClass c) => c == DeviceClass.Headphones ? "Headphones" : "Speaker";
    public static string Label(this VirtMode m) => m.ToString();
    public static string Label(this EqShape s) => s switch { EqShape.V => "V-shape", EqShape.U => "U-shape", _ => s.ToString() };
    public static string Label(this Toggle t) => t switch
    {
        Toggle.Eq => "EQ", Toggle.Bass => "Bass boost", Toggle.Autoeq => "AutoEQ", Toggle.Ddc => "DDC",
        Toggle.Comp => "Dynamics", Toggle.Dynbass => "Dynamic bass", _ => t.ToString(),
    };
}

/// <summary>Per-effect and master on/off state. Master off disables its children without touching their own switches.</summary>
public sealed record Switches(
    bool Space = true, bool Tone = true, bool Reverb = true, bool Virtualizer = true,
    bool Eq = true, bool Bass = true, bool Loudness = true,
    bool Autoeq = true, bool Ddc = true, bool Comp = true, bool DynBass = true, bool Warmth = true,
    bool Crossfeed = false, bool Widen = false, bool Convolver = false)
{
    public bool CrossfeedOn => Space && Crossfeed;
    public bool WidenOn => Space && Widen;
    public bool ConvolverOn => Space && Convolver;
    public bool ReverbOn => Space && Reverb;
    public bool VirtOn => Space && Virtualizer;
    public bool EqOn => Tone && Eq;
    public bool BassOn => Tone && Bass;
    public bool LoudnessOn => Tone && Loudness;
    public bool AutoEqOn => Tone && Autoeq;
    public bool DdcOn => Tone && Ddc;
    public bool CompOn => Tone && Comp;
    public bool DynBassOn => Tone && DynBass;
    public bool WarmthOn => Tone && Warmth;
}

/// <summary>Settings that only the full engine uses.</summary>
public sealed record CaptureFx(
    int CrossfeedMode = 0,
    /// <summary>Stereo widening, 0..100.</summary>
    int Widen = 60,
    /// <summary>"builtin:name" or "user:name"; empty when none is chosen.</summary>
    string ConvolverFile = "",
    /// <summary>The preamp cut: 0 or negative dB.</summary>
    float TrimDb = 0f,
    bool TrimOn = false)
{
    /// <summary>Crossfeed modes of the native engine, in its own order.</summary>
    public static readonly string[] CrossfeedModes = ["BS2B weak", "BS2B strong", "Out of head", "Surround 1", "Surround 2", "Realistic surround", "Natural externalisation"];
    /// <summary>The cut that is heard.</summary>
    public float Trim => TrimOn ? TrimDb : 0f;
    /// <summary>Turns the preamp on and down by the excess, from what is heard now.</summary>
    public CaptureFx Lowered(float excessDb) => this with { TrimDb = Math.Clamp(Trim - excessDb - .1f, -30f, 0f), TrimOn = true };
    /// <summary>The slider: moving it below 0 also turns the preamp on.</summary>
    public CaptureFx WithTrim(float db) => this with { TrimDb = Math.Clamp(db, -30f, 0f), TrimOn = TrimOn || db < 0f };
}

public sealed record Profile
{
    public SpaceConfig Space { get; init; } = new();
    public ToneConfig Tone { get; init; } = new();
    public Switches Switches { get; init; } = new();
    public string? Style { get; init; }
    public CaptureFx Capture { get; init; } = new();
    public EffectsConfig Fx { get; init; } = new();

    public string? StyleLabel => EffectStyle.All.FirstOrDefault(s => s.Id == Style)?.Label;

    public bool IsOn(Toggle t) => t switch
    {
        Toggle.Space => Switches.Space, Toggle.Tone => Switches.Tone, Toggle.Reverb => Switches.Reverb, Toggle.Virtualizer => Switches.Virtualizer,
        Toggle.Eq => Switches.Eq, Toggle.Bass => Switches.Bass, Toggle.Loudness => Switches.Loudness, Toggle.Limiter => Tone.Limiter,
        Toggle.Autoeq => Switches.Autoeq, Toggle.Ddc => Switches.Ddc, Toggle.Comp => Switches.Comp, Toggle.Dynbass => Switches.DynBass, _ => Switches.Warmth,
    };
    /// <summary>What actually runs: the switch and its master.</summary>
    public bool IsEffective(Toggle t) => t switch
    {
        Toggle.Space => Switches.Space, Toggle.Tone => Switches.Tone, Toggle.Reverb => Switches.ReverbOn, Toggle.Virtualizer => Switches.VirtOn,
        Toggle.Eq => Switches.EqOn, Toggle.Bass => Switches.BassOn, Toggle.Loudness => Switches.LoudnessOn, Toggle.Limiter => Switches.Tone && Tone.Limiter,
        Toggle.Autoeq => Switches.AutoEqOn, Toggle.Ddc => Switches.DdcOn, Toggle.Comp => Switches.CompOn, Toggle.Dynbass => Switches.DynBassOn, _ => Switches.WarmthOn,
    };
    public Profile With(Toggle t, bool on) => t switch
    {
        Toggle.Space => this with { Switches = Switches with { Space = on } }, Toggle.Tone => this with { Switches = Switches with { Tone = on } },
        Toggle.Reverb => this with { Switches = Switches with { Reverb = on } }, Toggle.Virtualizer => this with { Switches = Switches with { Virtualizer = on } },
        Toggle.Eq => this with { Switches = Switches with { Eq = on } }, Toggle.Bass => this with { Switches = Switches with { Bass = on } },
        Toggle.Loudness => this with { Switches = Switches with { Loudness = on } }, Toggle.Limiter => this with { Tone = Tone with { Limiter = on } },
        Toggle.Autoeq => this with { Switches = Switches with { Autoeq = on } }, Toggle.Ddc => this with { Switches = Switches with { Ddc = on } },
        Toggle.Comp => this with { Switches = Switches with { Comp = on } }, Toggle.Dynbass => this with { Switches = Switches with { DynBass = on } },
        _ => this with { Switches = Switches with { Warmth = on } },
    };
}

/// <summary>Everything an effect chain needs, computed once from a profile; null means that stage is off.</summary>
public sealed record EffectPlan(
    ReverbParams? Reverb, VirtParams? Virt,
    float[] EqGains, float[] EqEdges, float PreampDb, bool Limiter, int? LoudnessMb,
    bool DpOn, bool EqStageOn, float[] PostGains, bool PostStageOn,
    /// <summary>Input gain per channel (left, right): preamp plus balance.</summary>
    float[] InputGainsDb, MbcPlan Mbc, LimiterCfg LimiterCfg, EqBreakdown? Breakdown)
{
    public static EffectPlan Build(Profile p, DeviceCaps? caps = null, DeviceClass cls = DeviceClass.Headphones, string routeKey = "",
        AutoEqProfile? autoEq = null, DdcData? ddc = null, bool additive = false)
    {
        caps ??= DeviceCaps.Current();
        var sw = p.Switches; var t = p.Tone;
        var amount = p.Space.Amount / 100f;
        var rv = sw.ReverbOn && amount > 0f && p.Space.Controls.Wet > 0f ? ReverbMath.ToParams(p.Space.Controls, amount, caps) : null;
        var virt = sw.VirtOn ? VirtMath.ToParams(p.Space.VirtMode, p.Space.VirtStrength, amount, caps, cls, routeKey) : null;
        var night = sw.CompOn && t.Night;
        var limiter = sw.Tone && (t.Limiter || night);
        var b = EqLayers.Compute(p, cls == DeviceClass.Headphones ? autoEq : null, caps, ddc, additive);
        int? loud = sw.LoudnessOn && t.Loudness > 0 ? Math.Clamp(EqMath.LoudnessMb(t.Loudness), Math.Max(0, caps.LoudMinMb), caps.LoudMaxMb) : null;

        var dynBassDb = sw.DynBassOn && t.DynBass > 0 ? t.DynBass / 100f * MbcMath.MaxDynBassDb : 0f;
        var compAmt = sw.CompOn ? t.Dynamics / 100f : 0f;
        var warm = sw.WarmthOn ? t.Warmth / 100f : 0f;
        var mbc = MbcMath.Build(dynBassDb, compAmt, night, warm);
        float lo = Math.Max(EqLayers.MinDb, caps.DpMinDb), hi = Math.Min(EqLayers.MaxDb, caps.DpMaxDb);
        var post = Biquad.ToGrid(Layers.Warmth(warm)).Select(g => Math.Clamp(g, lo, hi)).ToArray();

        var autoOn = autoEq != null && cls == DeviceClass.Headphones && sw.AutoEqOn;
        var paraOn = sw.EqOn && p.Fx.Parametric.On && b.Parametric.Any(x => x != 0f);
        var layersOn = autoOn || paraOn || ((ddc ?? t.Ddc) != null && sw.DdcOn) ||
            (sw.Tone && (t.Target != TargetCurve.Off || t.BassTilt != 0f || t.TrebleTilt != 0f));
        var eqStage = sw.EqOn || (sw.BassOn && t.Bass > 0) || layersOn;
        var bal = sw.Tone ? Balance.Gains(t.Balance) : [0f, 0f];
        float[] inGains = [b.PreampDb + bal[0], b.PreampDb + bal[1]];
        var postOn = warm > 0f;
        var dpOn = eqStage || postOn || mbc.On || limiter || (sw.Tone && t.Balance != 0);
        return new EffectPlan(rv, virt, b.Clamped, Grid.Edges, b.PreampDb, limiter, loud, dpOn, eqStage, post, postOn, inGains, mbc,
            night ? LimiterCfg.Night : LimiterCfg.Default, b);
    }
}
