using static Tone.Core.Tests.Ref;

namespace Tone.Core.Tests;

public class ParityProfiles
{
    private static JsonNode? Dump(ReverbParams? r) => r == null ? null : new JsonObject
    {
        ["v"] = Arr(new float[] { r.RoomMb, r.RoomHfMb, r.DecayMs, r.DecayHfRatio, r.ReflectionsMb, r.ReflectionsDelayMs, r.ReverbMb, r.ReverbDelayMs, r.Diffusion, r.Density }),
        ["un"] = Arr(r.Unsupported.Select(x => (float)x)),
    };
    public static JsonNode? Virt(VirtParams? v) => v == null ? null : new JsonObject { ["binaural"] = v.Binaural, ["strength"] = v.Strength };
    public static JsonNode Reverb(ReverbParams? r) => Dump(r)!;
    public static JsonNode Mbc(MbcPlan m) => new JsonObject
    {
        ["on"] = m.On,
        ["bands"] = List(m.Bands, b => new JsonArray(b.Enabled, Num(b.CutoffHz), Num(b.AttackMs), Num(b.ReleaseMs), Num(b.Ratio), Num(b.ThresholdDb),
            Num(b.KneeDb), Num(b.NoiseGateDb), Num(b.ExpanderRatio), Num(b.PreGainDb), Num(b.PostGainDb))),
    };
    private static JsonNode Lim(LimiterCfg l) => Arr(new[] { l.AttackMs, l.ReleaseMs, l.Ratio, l.ThresholdDb, l.PostGainDb });

    private static JsonNode Plan(EffectPlan p) => new JsonObject
    {
        ["reverb"] = Dump(p.Reverb), ["virt"] = Virt(p.Virt), ["eq"] = Arr(p.EqGains), ["preamp"] = Num(p.PreampDb), ["limiter"] = p.Limiter,
        ["loud"] = p.LoudnessMb, ["dpOn"] = p.DpOn, ["eqOn"] = p.EqStageOn, ["post"] = Arr(p.PostGains), ["postOn"] = p.PostStageOn,
        ["in"] = Arr(p.InputGainsDb), ["mbc"] = Mbc(p.Mbc), ["lim"] = Lim(p.LimiterCfg),
        ["layers"] = p.Breakdown is { } b ? List(new[] { b.User, b.Bass, b.AutoEq, b.Target, b.Tilt, b.Ddc, b.Sum, b.Parametric }, x => Arr(x)) : null,
    };

    private static string? State(FxState? s) => s switch
    {
        null => null, FxState.Unavailable u => "unavailable: " + u.Why, FxState.Failed f => "failed: " + f.Error, _ => "ok",
    };
    private static JsonObject Map<TK>(IEnumerable<KeyValuePair<TK, FxState>> m, Func<TK, string> key) =>
        new(m.Select(p => new KeyValuePair<string, JsonNode?>(key(p.Key), State(p.Value))));

    private static JsonNode Fx(FxPlan x) => new JsonObject
    {
        ["left"] = List(x.Left, k => Arr(k)), ["right"] = List(x.Right, k => Arr(k)),
        ["ddc"] = x.Ddc is { } d ? Hash(d) : null,
        ["compander"] = x.Compander is { } c ? new JsonObject { ["tc"] = Num(c.TimeConstant), ["g"] = c.Granularity, ["r"] = c.Resolution, ["f"] = Arr(c.Freqs), ["gains"] = Arr(c.Gains) } : null,
        ["tube"] = x.Tube is { } t ? Num(t) : null,
        ["vbass"] = x.VirtualBass is { } v ? Arr(new[] { v.Strength, v.CutoffHz }) : null,
        ["loud"] = x.Loudness is { } l ? Arr(new[] { l.ReferenceDb, l.Strength }) : null,
        ["hearing"] = x.Hearing, ["parametric"] = x.Parametric,
        ["safety"] = x.Safety is { } s ? new JsonArray(s.AutoGuard, s.SpikeGuard, Num(s.MaxSplDb), Num(s.CeilingDba), s.Paused) : null,
        ["scripts"] = List(x.Scripts, p => new JsonArray(p.Key, p.Value.Id, p.Value.Text.Length, Hash(p.Value.Text))),
        ["scriptNotes"] = Map(x.ScriptNotes, k => k),
        ["preset"] = x.ReverbPreset, ["irMode"] = J.Name(x.IrMode), ["irNorm"] = x.IrNormalise,
        ["notes"] = Map(x.Notes, k => J.Name(k)),
    };

    private static JsonNode Capture(CapturePlan c) => new JsonObject
    {
        ["graphicEq"] = c.GraphicEq, ["l"] = Num(c.GainLeftDb), ["r"] = Num(c.GainRightDb), ["post"] = Num(c.PostGainDb),
        ["thr"] = Num(c.LimiterThresholdDb), ["rel"] = Num(c.LimiterReleaseMs), ["truePeak"] = c.TruePeak, ["crossfeed"] = c.CrossfeedMode,
        ["widen"] = c.Widen, ["conv"] = c.ConvolverFile, ["session"] = c.Session is { } s ? Plan(s) : null, ["fx"] = Fx(c.Fx),
    };

    public static readonly Lazy<Dictionary<string, string>> Scripts = new(() =>
        EelCatalog.All.ToDictionary(x => x.Id, x => File.ReadAllText(Path.Combine(Assets, "Liveprog", x.File))));

    [Fact]
    public void RandomProfilesLoadSaveAndPlanAsOnThePhone()
    {
        var cases = Load("profiles")["cases"].Objects().ToList();
        Assert.True(cases.Count >= 200);
        var status = new FxStatusStore();
        for (var n = 0; n < cases.Count; n++)
        {
            var c = cases[n];
            var at = $"case {n}";
            var p = ProfileJson.FromJson(c["in"]!.ToJsonString());
            Same(c["saved"], ProfileJson.ToJson(p), at + ".saved");
            Assert.Equal(p, ProfileJson.FromJson(ProfileJson.ToJson(p).ToJsonString()));
            var cls = c["cls"].S() == "HEADPHONES" ? DeviceClass.Headphones : DeviceClass.Speaker;
            var auto = c["autoEq"] is JsonObject a ? ProfileJson.AutoEq(a) : null;
            var ddc = c["ddc"] is JsonObject d ? ProfileJson.DdcFromJson(d) : null;
            var hearing = c["hearing"] is JsonObject h ? new HearingResult(h["l"].Floats().ToEqList(), h["r"].Floats().ToEqList()) : null;
            var have = c["scripts"]!.AsArray().ToDictionary(x => x.S(), x => Scripts.Value[x.S()]);
            var speaker = cls == DeviceClass.Speaker;
            var plan = EffectPlan.Build(p, DeviceCaps.Current(), cls, "r", auto, ddc);
            Same(c["plan"], Plan(plan), at + ".plan");
            Same(c["capture"], Capture(CapturePlan.Build(p, plan, new FxEnv(auto, ddc, hearing, have, speaker), status: status)), at + ".capture");

            var curve = CurveModel.Build(plan);
            Same(c["curve"], new JsonObject
            {
                ["total"] = Arr(curve.Total), ["layers"] = List(curve.Layers, l => l.Name), ["virt"] = curve.VirtLabel,
                ["halo"] = curve.Reverb is { } r1 ? Num(r1.Halo) : null, ["hf"] = curve.Reverb is { } r2 ? Num(r2.HfDamp) : null,
                ["range"] = Num(CurveModel.Range(curve)),
            }, at + ".curve");

            var i = 0;
            foreach (var x in c["pipeline"].Objects())
            {
                var stages = PipelineStages.Build(p, x["on"].B(), i == 1, auto != null, ddc ?? p.Tone.Ddc, hearing != null, speaker);
                Same(x["stages"], List(stages, s => new JsonArray(s.Name, s.On)), $"{at}.pipeline{i}");
                i++;
            }

            if (c["mapped"] == null) continue;
            Same(c["mapped"], DiagJson.Mapped(p), at + ".mapped");
            Same(c["ui"], DiagJson.Ui(p)["sliderPercent"], at + ".ui");
            var from = ProfileJson.FromJson(c["diffFrom"]!.ToJsonString());
            var diff = ChangeDiff.Describe(from, p, cls).Order(StringComparer.Ordinal);
            Same(c["diff"], List(diff, x => x), at + ".diff");
        }
    }
}
