namespace Tone.Core;

/// <summary>What a plan needs besides the profile.</summary>
public sealed record FxEnv(
    AutoEqProfile? AutoEq = null,
    DdcData? Ddc = null,
    /// <summary>Saved hearing match result for the current output.</summary>
    HearingResult? Hearing = null,
    /// <summary>Texts of the profile's running scripts by id; one that cannot be read is absent.</summary>
    IReadOnlyDictionary<string, string>? Scripts = null,
    bool Speaker = false);

public sealed record VbassPlan(float Strength, float CutoffHz);
public sealed record LoudPlan(double ReferenceDb, double Strength);
public sealed record SafetyPlan(bool AutoGuard, bool SpikeGuard, double MaxSplDb, double CeilingDba, bool Paused);
public sealed record ScriptPlan(string Id, string Text);

/// <summary>The extra effects of a plan; null or empty means off. Compared by value to find what changed.</summary>
public sealed record FxPlan
{
    /// <summary>Exact filters ahead of the engine, per channel: AutoEQ profile, parametric bands, hearing match.</summary>
    public EqList<EqList<double>> Left { get; init; } = EqList<EqList<double>>.Empty;
    public EqList<EqList<double>> Right { get; init; } = EqList<EqList<double>>.Empty;
    public string? Ddc { get; init; }
    public CompanderConfig? Compander { get; init; }
    /// <summary>Drive in dB.</summary>
    public float? Tube { get; init; }
    public VbassPlan? VirtualBass { get; init; }
    public LoudPlan? Loudness { get; init; }
    /// <summary>The filters include the hearing match, respectively the parametric EQ.</summary>
    public bool Hearing { get; init; }
    public bool Parametric { get; init; }
    public SafetyPlan? Safety { get; init; }
    /// <summary>Scripts to run, by engine slot; a slot without one is off.</summary>
    public EqMap<int, ScriptPlan> Scripts { get; init; } = EqMap<int, ScriptPlan>.Empty;
    /// <summary>Scripts that are wanted but cannot run, by id.</summary>
    public EqMap<string, FxState> ScriptNotes { get; init; } = EqMap<string, FxState>.Empty;
    public int? ReverbPreset { get; init; }
    public IrMode IrMode { get; init; } = IrMode.Original;
    public bool IrNormalise { get; init; }
    /// <summary>Effects that are wanted but cannot run, with the reason.</summary>
    public EqMap<FxId, FxState> Notes { get; init; } = EqMap<FxId, FxState>.Empty;

    /// <summary>Which of the equalisers the layers moved out of the graphic EQ.</summary>
    public sealed record Built(FxPlan Fx, bool ExactAutoEq, bool ExactParametric, bool ExactDdc);

    public static Built Build(Profile p, EffectPlan plan, FxEnv env, double fs = Biquad.Fs, FxStatusStore? status = null)
    {
        status ??= FxStatus.Shared;
        var sw = p.Switches; var c = p.Fx;
        var b = plan.Breakdown;
        List<EqList<double>> left = [], right = [];

        // AutoEQ: the profile's own filters are exact where the graphic EQ only has third-octave steps
        var auto = b != null && sw.AutoEqOn && b.AutoEq.Any(x => x != 0f) ? env.AutoEq : null;
        foreach (var f in auto?.Filters.Where(f => f.Enabled && f.GainDb != 0f) ?? [])
        {
            var k = Biquad.Coeffs(f.Type, f.Fc, f.GainDb, f.Q, fs).ToEqList();
            left.Add(k); right.Add(k);
        }
        var para = sw.EqOn && c.Parametric.On;
        if (para)
        {
            left.AddRange(Core.Parametric.Active(c.Parametric, true).Select(x => Core.Parametric.Coeffs(x, fs).ToEqList()));
            right.AddRange(Core.Parametric.Active(c.Parametric, false).Select(x => Core.Parametric.Coeffs(x, fs).ToEqList()));
        }

        var notes = new List<KeyValuePair<FxId, FxState>>();
        var ddcData = sw.DdcOn ? env.Ddc ?? p.Tone.Ddc : null;
        var text0 = ddcData?.Text is { Length: > 0 } t0 ? t0 : null;
        var ddcBlock = text0 != null ? status.BlockedReason(FxId.Ddc, text0.GetHashCode()) : null;
        var ddc = ddcBlock == null ? text0 : null;
        if (ddcData != null && ddc == null)
            notes.Add(new(FxId.Ddc, ddcBlock != null ? new FxState.Failed(ddcBlock) : new FxState.Unavailable("using the sampled curve for this file")));

        var tone = sw.Tone;
        var comp = tone && c.Compander.On ? c.Compander : null;
        float? tube = tone && c.Tube.On ? c.Tube.DriveDb : null;
        var vb = tone && c.VirtualBass.On && c.VirtualBass.Strength > 0 ? new VbassPlan(c.VirtualBass.Strength / 100f, c.VirtualBass.CutoffHz) : null;
        var loud = tone && c.Loudness.On && c.Loudness.Strength > 0 ? new LoudPlan(c.Loudness.ReferenceDb, c.Loudness.Strength / 100.0) : null;
        var hear = tone && c.Hearing.On && c.Hearing.Strength > 0 && !env.Speaker ? env.Hearing : null;
        if (hear != null)
        {
            var (l, r) = Core.Hearing.Filters(hear, c.Hearing.Strength / 100f, fs);
            left.AddRange(l.Select(x => x.ToEqList())); right.AddRange(r.Select(x => x.ToEqList()));
        }
        if (tone && c.Hearing.On && env.Hearing == null) notes.Add(new(FxId.Hearing, new FxState.Unavailable("no hearing test saved for this output")));
        var safety = c.EarSafety.On ? Safe(c.EarSafety, env.Speaker) : null;
        var scripts = new List<KeyValuePair<int, ScriptPlan>>();
        var scriptNotes = new List<KeyValuePair<string, FxState>>();
        foreach (var (slot, id) in c.LiveProg.Slots())
        {
            string? text = null;
            if (env.Scripts != null && env.Scripts.TryGetValue(id, out var raw))
                text = Apply(id, raw, c.LiveProg.Values.TryGetValue(id, out var v) ? v : EqMap<string, float>.Empty);
            var why = text != null ? status.BlockedScript(id, text.GetHashCode()) : null;
            if (text == null) scriptNotes.Add(new(id, new FxState.Unavailable("the script cannot be read")));
            else if (why != null) scriptNotes.Add(new(id, new FxState.Failed(why)));
            else scripts.Add(new(slot, new ScriptPlan(id, text)));
        }
        int? reverb = c.Reverb.UseEngine && sw.ReverbOn && p.Space.Amount > 0 ? c.Reverb.Preset : null;

        var fx = new FxPlan
        {
            Left = left.ToEqList(), Right = right.ToEqList(), Ddc = ddc, Compander = comp, Tube = tube, VirtualBass = vb, Loudness = loud,
            Hearing = hear != null, Parametric = para && c.Parametric.Bands.Count > 0, Safety = safety, Scripts = new(scripts),
            ScriptNotes = new(scriptNotes), ReverbPreset = reverb, IrMode = c.Convolver.Mode, IrNormalise = c.Convolver.Normalise, Notes = new(notes),
        };
        return new Built(fx, auto != null, para, ddc != null);
    }

    private static readonly Dictionary<string, (string Text, EqMap<string, float> Values, string Out)> Memo = [];

    /// <summary>The plan is rebuilt on every tick, so a script is only rewritten when it or its values change.</summary>
    private static string Apply(string id, string text, EqMap<string, float> values)
    {
        lock (Memo)
        {
            if (Memo.TryGetValue(id, out var m) && m.Text == text && m.Values.Equals(values)) return m.Out;
            var o = EelParser.Apply(text, values);
            Memo[id] = (text, values, o);
            return o;
        }
    }

    private static SafetyPlan Safe(EarSafetyConfig c, bool speaker) =>
        new(c.Mode == SafetyMode.AutoGuard, c.SpikeGuard, c.MaxSplDb, c.CeilingDba, c.SkipSpeaker && speaker);
}
