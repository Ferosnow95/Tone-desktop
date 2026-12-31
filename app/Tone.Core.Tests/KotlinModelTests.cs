namespace Tone.Core.Tests;

/// <summary>Assertions taken from the Kotlin unit tests: maths, layers, parsers, styles and saved profiles.</summary>
public class KotlinModelTests
{
    private const string Sample = """
        Preamp: -6.2 dB
        Filter 1: ON LSC Fc 105 Hz Gain 6.4 dB Q 0.70
        Filter 2: ON PK Fc 2870 Hz Gain -3.1 dB Q 1.85
        Filter 3: ON PK Fc 5600 Hz Gain 2.0 dB Q 3.20
        Filter 4: OFF PK Fc 8000 Hz Gain 5.0 dB Q 2.00
        Filter 5: ON HSC Fc 10000 Hz Gain -2.5 dB Q 0.70
        """;

    private static readonly EqList<float> Flat10 = new float[10].ToEqList();
    private static AutoEqProfile Auto()
    {
        var (pre, fl) = AutoEqParser.Parse(Sample)!.Value;
        return new AutoEqProfile("X", "src", "p", pre, fl);
    }
    private static Profile P(ToneConfig? t = null, Switches? s = null) => new() { Tone = t ?? new ToneConfig(), Switches = s ?? new Switches() };
    private static int At(float hz) => Array.IndexOf(Grid.Centers.ToArray(), hz);
    private static void Near(double expected, double actual, double tol) => Assert.InRange(actual, expected - tol, expected + tol);
    private static void Near(float[] expected, float[] actual, double tol)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++) Near(expected[i], actual[i], tol);
    }
    private static Profile Reload(Profile p) => ProfileJson.FromJson(ProfileJson.ToJson(p).ToJsonString());
    private static string Text(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Reference", "ddc", name));

    [Fact]
    public void ShapesClampsAndGraphMapping()
    {
        Assert.Equal([6f, 5f, 3.5f, 1.5f, 0f, -.5f, 0f, 1.8f, 4f, 6f], EqMath.ShapeGains(EqShape.V, 100));
        Assert.Equal(Flat10, EqMath.ShapeGains(EqShape.V, 0));
        Near(3f, EqMath.ShapeGains(EqShape.V, 50)[0], 1e-4);
        Assert.Equal(Flat10, EqMath.ShapeGains(EqShape.Flat, 100));
        Near(-2f, EqMath.ShapeGains(EqShape.U, 100)[4], 1e-4);
        Near(6f, EqMath.ShapeGains(EqShape.V, 250)[0], 1e-4);
        Assert.Equal(12f, EqMath.ClampGain(30f)); Assert.Equal(-12f, EqMath.ClampGain(-99f));
        Assert.Equal(2.5f, EqMath.ClampGain(2.6f)); Assert.Equal(-3f, EqMath.ClampGain(-3.2f));
        const float h = 190f, pad = 14f;
        foreach (var g in new[] { -12f, -6f, -0.5f, 0f, 1.5f, 12f }) Near(g, EqMath.YToGain(EqMath.GainToY(g, h, pad), h, pad), .01);
        Assert.Equal(12f, EqMath.YToGain(-500f, h, pad));
        Assert.Equal(-12f, EqMath.YToGain(9999f, h, pad));
        Assert.Equal(0f, EqMath.YToGain(h / 2, h, pad));
        Assert.True(EqMath.GainToY(6f, h, pad) < EqMath.GainToY(-6f, h, pad));
    }

    [Fact]
    public void CurvesShelvesPreampAndScales()
    {
        float[] xs = [0f, 10f, 20f, 30f], ys = [5f, -3f, 8f, 0f];
        var s = EqMath.CatmullRom(xs, ys);
        Assert.Equal(3, s.Count);
        for (var i = 0; i < s.Count; i++) { Near(xs[i + 1], s[i].X, 1e-5); Near(ys[i + 1], s[i].Y, 1e-5); }
        Assert.All(EqMath.CatmullRom([0f, 1f, 2f], [4f, 4f, 4f]), x => { Assert.Equal(4f, x.C1y); Assert.Equal(4f, x.C2y); });
        Near(5f, EqMath.ShelfDb(120f, 10f), 1e-4);
        Assert.True(EqMath.ShelfDb(32f, 10f) > EqMath.ShelfDb(250f, 10f));
        Assert.True(EqMath.ShelfDb(16000f, 10f) < .1f);
        Assert.Equal(0f, EqMath.ShelfDb(32f, 0f));
        var e = EqMath.BandEdges();
        Assert.Equal(10, e.Length); Assert.Equal(20000f, e[^1]);
        for (var i = 1; i < e.Length; i++) Assert.True(e[i] > e[i - 1]);
        Near(Math.Sqrt(32.0 * 64.0), e[0], 1e-3);
        var v = EqMath.ShapeGains(EqShape.V, 100);
        var c = EqMath.Combined(v, 10f);
        Assert.All(c, x => Assert.InRange(x, -15f, 15f));
        Assert.True(c[0] > v[0] + 8f);
        Near(v[9], c[9], .2);
        Assert.Equal(15f, EqMath.Combined(Enumerable.Repeat(12f, 10).ToList(), 10f)[0]);
        Assert.Equal(0f, EqMath.PreampDb([10f, 0f, -3f], true));
        Assert.Equal(-5f, EqMath.PreampDb([10f, 0f, -3f], false));
        Assert.Equal(0f, EqMath.PreampDb([-2f, -1f], false));
        Assert.Equal(0, EqMath.LoudnessMb(0)); Assert.Equal(300, EqMath.LoudnessMb(30)); Assert.Equal(1000, EqMath.LoudnessMb(100));
        Assert.Equal(4f, EqMath.BassDb(40)); Assert.Equal(10f, EqMath.BassDb(500));
    }

    [Fact]
    public void AutoEqTextAndIndex()
    {
        var (pre, fl) = AutoEqParser.Parse(Sample)!.Value;
        Assert.Equal(-6.2f, pre);
        Assert.Equal(5, fl.Count);
        Assert.Equal(new ParamFilter(FilterType.Lsc, 105f, 6.4f, 0.7f), fl[0]);
        Assert.Equal(FilterType.Pk, fl[1].Type); Assert.Equal(1.85f, fl[1].Q);
        Assert.False(fl[3].Enabled);
        Assert.Equal(FilterType.Hsc, fl[4].Type);
        Assert.Null(AutoEqParser.Parse("Preamp: -3 dB\nnothing here"));

        var l = AutoEqParser.ParseIndex("""
            # Index
            - [Sennheiser HD 600](./oratory1990/over-ear/Sennheiser%20HD%20600) by oratory1990
            - [1MORE Aero (ANC Off)](./HypetheSonics/GRAS%20RA0045%20in-ear/1MORE%20Aero%20(ANC%20Off)) by HypetheSonics on GRAS RA0045
            """);
        Assert.Equal(2, l.Count);
        Assert.Equal(("Sennheiser HD 600", "oratory1990", "over-ear"), (l[0].Name, l[0].Source, l[0].Form));
        Assert.Equal("1MORE Aero (ANC Off)", l[1].Name); Assert.Equal("GRAS RA0045", l[1].Detail);
        Assert.Equal("https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/oratory1990/over-ear/Sennheiser%20HD%20600/Sennheiser%20HD%20600%20ParametricEQ.txt",
            AutoEqParser.ProfileUrl(l[0]));
        Assert.EndsWith("/1MORE%20Aero%20(ANC%20Off)%20ParametricEQ.txt", AutoEqParser.ProfileUrl(l[1]));
        Assert.Equal([l[0]], AutoEqParser.Search(l, "hd 600"));
        Assert.Equal([l[1]], AutoEqParser.Search(l, "gras aero"));
        const string s = "Beats Solo3+ (ANC) é";
        Assert.Equal(s, Pct.Decode(Pct.Encode(s)));
    }

    [Fact]
    public void FiltersMapOntoTheGrid()
    {
        var g = Biquad.ToGrid(Auto().Filters);
        Assert.Equal(Grid.N, g.Length);
        Assert.InRange(g[0], 5f, 7f);
        Assert.True(g[At(2500f)] < -1f);
        var pk = Biquad.ToGrid([new ParamFilter(FilterType.Pk, 1000f, 6f, 1f)]);
        Assert.Equal(At(1000f), Array.IndexOf(pk, pk.Max()));
        Near(6f, pk[At(1000f)], .8);
        Near(0f, pk[0], .2);
    }

    [Fact]
    public void LayersSumInDbAndTheirSwitchesRemoveThem()
    {
        var auto = Auto();
        var flat = new ToneConfig { Shape = EqShape.Flat, Base = EqShape.Flat, Gains = Flat10, Bass = 0, Loudness = 0 };
        var only = EqLayers.Compute(P(flat), auto);
        Near(Biquad.ToGrid(auto.Filters), only.AutoEq, 1e-4);
        Near(only.AutoEq, only.Sum, 1e-4);
        var gains = Enumerable.Range(0, 10).Select(i => i == 5 ? 3f : 0f).ToEqList();
        var both = EqLayers.Compute(P(flat with { Gains = gains }), auto);
        var user = Layers.UserCurve(gains);
        for (var i = 0; i < Grid.N; i++) Near(only.AutoEq[i] + user[i], both.Sum[i], 1e-3);
        Near(-6.2f, both.PreampDb, 1e-4);

        var plain = new ToneConfig { Gains = Flat10, Bass = 0 };
        var off = EqLayers.Compute(P(plain, new Switches(Autoeq: false)), auto);
        Assert.All(off.AutoEq, x => Assert.Equal(0f, x));
        Assert.Equal(0f, off.PreampDb);
        Assert.All(EqLayers.Compute(P(plain with { BassTilt = 3f }, new Switches(Tone: false)), auto).Sum, x => Assert.Equal(0f, x));

        var p = P(new ToneConfig { Balance = -50 });
        var plan = EffectPlan.Build(p, routeKey: "Bluetooth", autoEq: auto);
        Assert.True(plan.EqStageOn && plan.DpOn);
        Near(plan.PreampDb, plan.InputGainsDb[0], 1e-4);
        Assert.True(plan.InputGainsDb[1] < plan.PreampDb - 5f);
        var speaker = EffectPlan.Build(p, cls: DeviceClass.Speaker, routeKey: "speaker", autoEq: auto);
        Assert.Equal(0f, speaker.Breakdown!.AutoEq.Max());
    }

    [Fact]
    public void TargetsTiltsAndTheBassTuner()
    {
        Assert.True(Layers.Target(TargetCurve.Harman, false)[0] > 3f);
        Assert.All(Layers.Target(TargetCurve.Harman, true), x => Assert.True(Math.Abs(x) < 1e-4f));
        Assert.True(Layers.Target(TargetCurve.HarmanBass, true)[0] > 2f);
        Assert.True(Layers.Target(TargetCurve.Neutral, true)[0] < -3f);
        Assert.All(Layers.Target(TargetCurve.Off, true), x => Assert.Equal(0f, x));
        var t = Layers.Tilt(4f, 0f); Assert.True(t[0] > 3.5f && t[Grid.N - 1] < .1f);
        var u = Layers.Tilt(0f, -4f); Assert.True(u[Grid.N - 1] < -3f && Math.Abs(u[0]) < .1f);
        Assert.True(Layers.BassShelf(6f, 200)[At(125f)] > Layers.BassShelf(6f, 60)[At(125f)]);
        Near(3f, Layers.BassShelf(6f, 100)[At(100f)], 1e-3);
        var boosted = P(new ToneConfig { Bass = 100, Limiter = false });
        Assert.True(EqLayers.Compute(boosted, null).PreampDb < 0f);
        Assert.Equal(0f, EqLayers.Compute(boosted with { Tone = boosted.Tone with { Limiter = true } }, null).PreampDb);
        Assert.Equal([0f, 0f], Balance.Gains(0));
        var l = Balance.Gains(-100); Assert.Equal(0f, l[0]); Assert.Equal(Balance.FloorDb, l[1]);
        var h = Balance.Gains(50); Near(-6.02f, h[0], .05); Assert.Equal(0f, h[1]);
    }

    [Fact]
    public void DynamicBassNightModeAndWarmth()
    {
        var b = MbcMath.DynBass(8f);
        float Gain(float db) => MbcMath.StaticGainDb(db, b.PreGainDb, b.ThresholdDb, b.Ratio, b.PostGainDb);
        Near(8f, Gain(-50f), 1e-3);
        Near(0f, Gain(-6f), 1e-3);
        Assert.True(Gain(-30f) > Gain(-12f));
        Assert.InRange(Gain(-12f), 0f, 8f);
        var p = MbcMath.Build(0f, 0f, true, 0f);
        Assert.True(p.On);
        Assert.All(p.Bands, x => Assert.True(x.Enabled && x.Ratio >= 4f && x.PostGainDb > 6f && x.ThresholdDb <= -30f));
        var band = p.Bands[1];
        var quiet = MbcMath.StaticGainDb(-50f, 0f, band.ThresholdDb, band.Ratio, band.PostGainDb);
        var loud = MbcMath.StaticGainDb(-6f, 0f, band.ThresholdDb, band.Ratio, band.PostGainDb);
        Assert.True(quiet > 0f && loud < quiet - 10f);
        var night = EffectPlan.Build(P(new ToneConfig { Night = true, Limiter = false }));
        Assert.True(night.Limiter); Assert.Equal(LimiterCfg.Night, night.LimiterCfg); Assert.True(night.Mbc.On);
        Assert.False(MbcMath.Build(0f, 0f, false, 0f).On);
        Assert.False(EffectPlan.Build(new Profile()).Mbc.On);
        var w = MbcMath.Build(0f, 0f, false, .6f);
        Assert.Equal([false, true, true, false], w.Bands.Select(x => x.Enabled));
        Assert.True(w.On);
        Assert.True(EffectPlan.Build(P(new ToneConfig { Warmth = 60 })).PostStageOn);
        Assert.False(EffectPlan.Build(P(new ToneConfig { Warmth = 60 }, new Switches(Warmth: false))).PostStageOn);
    }

    /// <summary>Feedback-form coefficients of the filters as a .vdc line.</summary>
    private static string VdcLine(int sr, params ParamFilter[] f) => $"SR_{sr}:" + string.Join(",", f.Select(x =>
    {
        var k = Biquad.Coeffs(x.Type, x.Fc, x.GainDb, x.Q, sr);
        return string.Join(",", new[] { k[0], k[1], k[2], -k[3], -k[4] }.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
    }));

    [Fact]
    public void DdcFilesInBothSignForms()
    {
        var pk = new ParamFilter(FilterType.Pk, 100f, 5f, .8f);
        var hs = new ParamFilter(FilterType.Hsc, 8000f, -4f, .7f);
        var d = DdcParser.Parse("t.vdc", VdcLine(44100, pk) + "\n" + VdcLine(48000, pk, hs))!;
        Assert.Equal((48000, 2), (d.SampleRate, d.Sections));
        Near(Biquad.ToGrid([pk, hs]), d.Gains.ToArray(), .15);
        var low = new ParamFilter(FilterType.Pk, 60f, 6f, 1f);
        var std = DdcParser.Parse("std", "SR_44100:" + string.Join(",", Biquad.Coeffs(low.Type, low.Fc, low.GainDb, low.Q, 44100).Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture))))!;
        Assert.Equal(44100, std.SampleRate);
        Near(Biquad.ToGrid([low])[At(63f)], std.Gains[At(63f)], 1);
        Assert.Null(DdcParser.Parse("x", "hello"));
        Assert.Null(DdcParser.Parse("x", "SR_44100:1,2"));
        Assert.Null(DdcParser.Parse("x", "SR_44100:1,0,0,9,9"));
    }

    [Fact]
    public void DdcSurvivesJsonAndFeedsTheCurve()
    {
        var d = DdcParser.Parse("t", VdcLine(48000, new ParamFilter(FilterType.Pk, 200f, 4f, 1f)))!;
        var back = Reload(P(new ToneConfig { Ddc = d, Gains = Flat10, Bass = 0 }));
        Assert.Equal(d.Gains, back.Tone.Ddc!.Gains);
        var b = EqLayers.Compute(back, null);
        Assert.True(b.Ddc.Max() > 3f); Near(b.Ddc.Max(), b.Sum.Max(), 1e-3);
        Assert.True(b.PreampDb < -3f);
        Assert.All(EqLayers.Compute(back.With(Toggle.Ddc, false), null).Ddc, x => Assert.Equal(0f, x));
    }

    [Fact]
    public void RealDdcFiles()
    {
        foreach (var n in new[] { "soundmagic_e10.vdc", "lg_hbs800.vdc", "icesound_test.vdc" })
        {
            var line = System.Text.RegularExpressions.Regex.Match(Text(n), "SR_48000:(.*)").Groups[1].Value;
            var sections = line.Split(',').Select(x => double.Parse(x.Trim(), System.Globalization.CultureInfo.InvariantCulture)).Chunk(5).ToList();
            Assert.Contains(sections, s => !Biquad.Stable(s[3], s[4]));
            Assert.All(sections, s => Assert.True(Math.Abs(s[4]) <= 1 + 1e-9 && Math.Abs(s[3]) <= 1 - s[4] + 1e-9));
            var d = DdcParser.Parse(n, Text(n))!;
            Assert.Equal((48000, sections.Count, Grid.N), (d.SampleRate, d.Sections, d.Gains.Count));
            Assert.All(d.Gains, x => Assert.True(Math.Abs(x) < 30f));
        }
        var e10 = DdcParser.Parse("E10", Text("soundmagic_e10.vdc"))!;
        Assert.Equal(3, e10.Sections);
        Assert.InRange(e10.Gains.Max(), .5f, 12f);
        Assert.Equal(12, DdcParser.Parse("ice", Text("icesound_test.vdc"))!.Sections);
        Assert.Null(DdcParser.Parse("empty", Text("empty.vdc")));
    }

    [Fact]
    public void DdcIndexStoreAndLookup()
    {
        var l = DdcIndex.Parse("j|DDC/Sony MDR-7506.vdc\np|ViperVDC/LG HBS-800.vdc\nbad line\nj|DDC/readme.txt");
        Assert.Equal(2, l.Count); Assert.Equal("Sony MDR-7506", l[0].Name); Assert.Equal("jadilson12/Viper4Android-presets", l[0].Repo);
        Assert.Equal("https://raw.githubusercontent.com/programminghoch10/ViPER4AndroidRepackaged/HEAD/ViperVDC/LG%20HBS-800.vdc", DdcIndex.Url(l[1]));
        Assert.Equal([l[1]], DdcIndex.Search(l, "hbs"));
        Assert.Equal(["DDC/A B.vdc"], DdcIndex.ParseTree("""{"tree":[{"path":"DDC","type":"tree"},{"path":"DDC/A B.vdc","type":"blob"},{"path":"x.txt","type":"blob"}]}"""));
        Assert.True(DdcIndex.Parse(File.ReadAllText(Path.Combine(Ref.Assets, "ddc_index.txt"))).Count > 400);

        var d = new DdcData("x", 48000, 2, Enumerable.Range(0, Grid.N).Select(i => i / 10f).ToEqList());
        var m = DdcStore.FromJson(DdcStore.ToJson(new Dictionary<string, DdcAssign> { ["Bluetooth:AA"] = new("Bluetooth:AA", "Buds", d) }));
        Assert.Equal(d, m["Bluetooth:AA"].Data);
        Assert.NotNull(DdcStore.Lookup(m, new RouteInfo(DeviceClass.Headphones, "Bluetooth", "buds", "ZZ")));
        Assert.Null(DdcStore.Lookup(m, new RouteInfo(DeviceClass.Speaker, "speaker", "buds")));
        var plan = EffectPlan.Build(P(new ToneConfig { Bass = 0 }), routeKey: "Bluetooth", ddc: d);
        Assert.True(plan.Breakdown!.Ddc.Max() > 2f);
    }

    [Fact]
    public void AutoEqStoreRoundTripAndLookup()
    {
        var auto = Auto() with { Name = "Sony WH-1000XM5", Edited = true };
        var a = new AutoEqAssign("Bluetooth:AA:BB", "WH-1000XM5", auto);
        var m = AutoEqStore.FromJson(AutoEqStore.ToJson(new Dictionary<string, AutoEqAssign> { [a.Key] = a }));
        Assert.Equal(a, m[a.Key]);
        RouteInfo Bt(string name, string address) => new(DeviceClass.Headphones, "Bluetooth", name, address);
        Assert.Equal(a, AutoEqStore.Lookup(m, Bt("WH-1000XM5", "AA:BB")));
        Assert.Equal(a, AutoEqStore.Lookup(m, Bt("wh-1000xm5", "CC:DD")));
        Assert.Null(AutoEqStore.Lookup(m, Bt("Other", "EE")));
        Assert.Null(AutoEqStore.Lookup(m, new RouteInfo(DeviceClass.Speaker, "speaker", "WH-1000XM5")));
    }

    [Fact]
    public void StylesApplyAndKeepTheNewEffects()
    {
        var fx = new EffectsConfig
        {
            Tube = new TubeConfig(true, 4f), Reverb = new ReverbEngineConfig(19, true), LiveProg = new LiveProgConfig().Depth(true),
            Parametric = new ParametricConfig(true, [new PeqBand()]),
        };
        foreach (var st in EffectStyle.All)
        {
            var p = st.Apply(new Profile());
            Assert.True(p.Switches.Space && p.Space.Amount > 0, st.Id);
            Assert.Equal(fx, st.Apply(new Profile { Fx = fx }).Fx);
        }
        var club = EffectStyle.All.First(x => x.Id == "club").Apply(new Profile());
        Assert.Equal(80, club.Tone.BassFreq); Assert.True(club.Tone.DynBass > 0);
    }

    [Fact]
    public void ParametricTakesThePlaceOfTheSliders()
    {
        var p = P(new ToneConfig { Gains = Enumerable.Repeat(6f, 10).ToEqList(), Bass = 0, Loudness = 0 });
        float[] Sum(Profile q) => EqLayers.Compute(q, null).Sum;
        Assert.Contains(Sum(p), x => x > 3f);
        Assert.All(Sum(p with { Fx = new EffectsConfig { Parametric = new ParametricConfig(true, []) } }), x => Assert.Equal(0f, x));
        var off = p with { Switches = p.Switches with { Eq = false }, Fx = new EffectsConfig { Parametric = new ParametricConfig(true, [new PeqBand(GainDb: 6f)]) } };
        Assert.All(Sum(off), x => Assert.Equal(0f, x));
    }

    [Fact]
    public void PreampCuts()
    {
        var c = new CaptureFx().Lowered(3f);
        Assert.True(c.TrimOn); Near(-3.1f, c.Trim, 1e-4);
        Near(-5.2f, c.Lowered(2f).Trim, 1e-4);
        Assert.Equal(-30f, c.Lowered(99f).Trim);
        var off = new CaptureFx(TrimDb: -12f, TrimOn: false);
        Assert.Equal(0f, off.Trim);
        Near(-2.1f, off.Lowered(2f).Trim, 1e-4);
        Assert.True(new CaptureFx().WithTrim(-1f).TrimOn); Assert.False(new CaptureFx().WithTrim(0f).TrimOn);

        CaptureFx Load(double trim, bool? on)
        {
            var o = ProfileJson.ToJson(new Profile());
            var cap = o["capture"]!.AsObject();
            cap["trimDb"] = trim;
            if (on == null) cap.Remove("trimOn"); else cap["trimOn"] = on;
            return ProfileJson.FromJson(o.ToJsonString()).Capture;
        }
        Assert.Equal(-4f, Load(-4, null).Trim);
        Assert.False(Load(0, null).TrimOn);
        Assert.Equal(0f, Load(-4, false).Trim); Assert.Equal(-4f, Load(-4, false).TrimDb);
    }

    [Fact]
    public void SavedProfilesRoundTripAndOlderOnesGetDefaults()
    {
        var p = new Profile
        {
            Tone = new ToneConfig { BassFreq = 90, Target = TargetCurve.HarmanBass, BassTilt = -2.5f, TrebleTilt = 1.5f, Balance = 30, Warmth = 40, DynBass = 55, Dynamics = 35, Night = true },
            Switches = new Switches(Autoeq: false, Comp: false, DynBass: false, Warmth: false, Ddc: false), Style = "club",
        };
        var b = Reload(p);
        Assert.Equal(p.Tone, b.Tone); Assert.Equal(p.Switches, b.Switches); Assert.Equal("club", b.Style);

        var room = new Profile
        {
            Space = new SpaceConfig(RoomPreset.Cathedral, RoomPreset.Cathedral.Controls() with { Wet = .33f }, VirtMode.Speaker, .4f, 21, null),
            Tone = new ToneConfig { Shape = EqShape.Custom, Base = EqShape.U, Depth = 55, Gains = Enumerable.Range(0, 10).Select(i => i - 4.5f).ToEqList(), Bass = 12, Loudness = 77, Limiter = false },
        };
        var r = Reload(room);
        Assert.Equal((RoomPreset.Cathedral, VirtMode.Speaker, 21), (r.Space.Room, r.Space.VirtMode, r.Space.Amount));
        Near(.33f, r.Space.Controls.Wet, 1e-4); Assert.Null(r.Space.PresetId);
        Assert.Equal(room.Tone.Gains, r.Tone.Gains); Assert.Equal(EqShape.U, r.Tone.Base); Assert.False(r.Tone.Limiter);

        var broken = ProfileJson.FromJson("""{"gains":[1,2],"amount":999,"room":"nope"}""");
        Assert.Equal((100, RoomPreset.Hall, 10), (broken.Space.Amount, broken.Space.Room, broken.Tone.Gains.Count));

        var old = ProfileJson.ToJson(new Profile());
        foreach (var k in new[] { "bassFreq", "target", "balance", "ddc", "style", "night", "capture", "fx" }) old.Remove(k);
        foreach (var k in new[] { "crossfeed", "widen", "convolver" }) old["switches"]!.AsObject().Remove(k);
        var back = ProfileJson.FromJson(old.ToJsonString());
        Assert.Equal(new ToneConfig().Target, back.Tone.Target);
        Assert.Equal(new CaptureFx(), back.Capture);
        Assert.Equal(new EffectsConfig(), back.Fx);
        Assert.False(back.Switches.Crossfeed || back.Switches.Widen || back.Switches.Convolver);

        var q = new Profile { Switches = new Switches(Crossfeed: true, Convolver: true), Capture = new CaptureFx(5, 30, "user:a.wav", -3f) };
        Assert.Equal(q.Capture, Reload(q).Capture); Assert.Equal(q.Switches, Reload(q).Switches);
        var sw = Reload(new Profile().With(Toggle.Reverb, false).With(Toggle.Tone, false).With(Toggle.Limiter, false));
        Assert.False(sw.Switches.Reverb || sw.Switches.Tone || sw.Tone.Limiter); Assert.True(sw.Switches.Eq);
        Assert.True(ProfileJson.FromJson("{}").Switches.Space);
        Assert.Equal(VirtMode.Auto, ProfileJson.FromJson("""{"space":{"virtMode":"SPEAKER"}}""").Space.VirtMode);
    }

    [Fact]
    public void ProfilesWrittenByAnEarlierVersionLoseNothing()
    {
        var cases = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Reference", "upgrade0311.txt")).ReplaceLineEndings("\n")
            .Split("\n#####\n").Where(x => x.Trim().Length > 0).Select(x => x.Split("\n=====\n")[0]).ToList();
        Assert.Equal(3, cases.Count);
        foreach (var json in cases)
        {
            var p = ProfileJson.FromJson(json);
            Assert.Equal(new EffectsConfig(), p.Fx);
            Assert.Equal(new FxPlan(), CapturePlan.Build(p, EffectPlan.Build(p, routeKey: "Bluetooth"), status: new FxStatusStore()).Fx);
            Has(JsonNode.Parse(json), JsonNode.Parse(ProfileJson.ToJson(p).ToJsonString()), "$");
        }

        // numbers compare by value, and new keys are allowed
        static void Has(JsonNode? want, JsonNode? got, string path)
        {
            if (want is JsonObject o)
            {
                var g = Assert.IsType<JsonObject>(got);
                foreach (var (k, v) in o) Has(v, g[k], $"{path}.{k}");
            }
            else if (want is JsonArray a)
            {
                var g = Assert.IsType<JsonArray>(got);
                Assert.Equal(a.Count, g.Count);
                for (var i = 0; i < a.Count; i++) Has(a[i], g[i], $"{path}[{i}]");
            }
            else if (want?.GetValueKind() == System.Text.Json.JsonValueKind.Number) Assert.True(want.F() == got.F(), path);
            else Assert.True(want?.ToJsonString() == got?.ToJsonString(), path);
        }
    }

    [Fact]
    public void MasterSwitchesAndOffEffects()
    {
        var p = new Profile();
        var spaceOff = p.With(Toggle.Space, false);
        Assert.True(spaceOff.Switches.Reverb && spaceOff.Switches.Virtualizer);
        var plan = EffectPlan.Build(spaceOff);
        Assert.Null(plan.Reverb); Assert.Null(plan.Virt); Assert.NotNull(plan.LoudnessMb);
        Assert.Equivalent(EffectPlan.Build(p).Reverb, EffectPlan.Build(spaceOff.With(Toggle.Space, true)).Reverb);
        var toneOff = EffectPlan.Build(p.With(Toggle.Tone, false));
        Assert.Null(toneOff.LoudnessMb); Assert.False(toneOff.DpOn); Assert.False(toneOff.Limiter); Assert.NotNull(toneOff.Reverb);
        Assert.Null(EffectPlan.Build(p.With(Toggle.Reverb, false)).Reverb);
        Assert.Null(EffectPlan.Build(p.With(Toggle.Virtualizer, false)).Virt);
        Assert.Null(EffectPlan.Build(p.With(Toggle.Loudness, false)).LoudnessMb);
        var noEqBass = EffectPlan.Build(p.With(Toggle.Eq, false).With(Toggle.Bass, false));
        Assert.True(noEqBass.DpOn); Assert.False(noEqBass.EqStageOn);
        Assert.False(EffectPlan.Build(p.With(Toggle.Eq, false).With(Toggle.Bass, false).With(Toggle.Limiter, false)).DpOn);
        var eqOnly = EffectPlan.Build(p.With(Toggle.Bass, false).With(Toggle.Limiter, false));
        Assert.True(eqOnly.DpOn && eqOnly.EqStageOn);
        var tone = p.With(Toggle.Tone, false);
        Assert.True(tone.IsOn(Toggle.Eq)); Assert.False(tone.IsEffective(Toggle.Eq)); Assert.False(tone.IsEffective(Toggle.Limiter));
        Assert.True(tone.IsEffective(Toggle.Reverb));
        Assert.Equal(VirtMode.Off, new SpaceConfig { VirtMode = VirtMode.Off }.WithPreset(SpaceConfig.Presets[0]).VirtMode);
    }

    [Fact]
    public void RoomPresetsAndReverbMapping()
    {
        foreach (var r in Enum.GetValues<RoomPreset>())
            foreach (var amount in new[] { 0f, .25f, .68f, 1f })
                Assert.True(ReverbMath.InRange(ReverbMath.ToParams(r.Controls(), amount)), $"{r} @ {amount}");
        var d = new[] { RoomPreset.SmallRoom, RoomPreset.Studio, RoomPreset.Hall, RoomPreset.LargeHall, RoomPreset.Cathedral }
            .Select(x => ReverbMath.ToParams(x.Controls(), 1f).DecayMs).ToList();
        Assert.Equal(d.Order(), d);
        Assert.All(d, x => Assert.True(x <= 7000));
        Assert.InRange(d[^1], 5000, 7000);
        Assert.True(d[0] < 1000);
        Assert.InRange(ReverbMath.ToParams(RoomPreset.Hall.Controls(), 1f).DecayMs, 2000, 3200);
        Assert.Equal(300, ReverbMath.DecayBaseMs(0f)); Assert.Equal(7000, ReverbMath.DecayBaseMs(1f)); Assert.Equal(300, ReverbMath.DecayBaseMs(-5f));
        Assert.Equal(4000, ReverbMath.DecayBaseMs(1f, 4000));
        Assert.InRange(ReverbMath.DecayBaseMs(.5f), 1300, 1600);

        var full = ReverbMath.ToParams(RoomPreset.Hall.Controls(), 1f);
        var half = ReverbMath.ToParams(RoomPreset.Hall.Controls(), .5f);
        Assert.True(full.ReverbMb > half.ReverbMb);
        Assert.Equal(850, VirtMath.ToParams(VirtMode.Headphones, .85f, 1f)!.Strength);
        Assert.Equal(425, VirtMath.ToParams(VirtMode.Headphones, .85f, .5f)!.Strength);
        Assert.Null(VirtMath.ToParams(VirtMode.Headphones, .85f, 0f));
        Assert.True(VirtMath.ToParams(VirtMode.Headphones, 1f, 1f)!.Binaural);
        Assert.False(VirtMath.ToParams(VirtMode.Speaker, 1f, 1f)!.Binaural);
        Assert.Null(VirtMath.ToParams(VirtMode.Off, 1f, 1f));
        var bright = ReverbMath.ToParams(RoomPreset.Plate.Controls() with { Damping = 0f }, 1f);
        var dark = ReverbMath.ToParams(RoomPreset.Plate.Controls() with { Damping = 1f }, 1f);
        Assert.True(dark.RoomHfMb < bright.RoomHfMb && dark.DecayHfRatio < bright.DecayHfRatio);

        Assert.Equal(["Intimate", "Studio", "Concert hall", "Open air"], SpaceConfig.Presets.Select(x => x.Label));
        foreach (var s in SpaceConfig.Presets) Assert.True(ReverbMath.InRange(ReverbMath.ToParams(s.Controls, s.Amount / 100f)));
        var hall = new SpaceConfig().WithPreset(SpaceConfig.Presets[2]);
        Assert.Equal(("Concert hall", 68), (hall.PresetLabel, hall.Amount));
        Assert.Equal("Custom", hall.Custom().PresetLabel);
        var plan = EffectPlan.Build(new Profile());
        Assert.NotNull(plan.Reverb); Assert.NotNull(plan.Virt);
        Assert.True(plan.Limiter); Assert.Equal(0f, plan.PreampDb);
        Assert.Equal((Grid.N, 300), (plan.EqGains.Length, plan.LoudnessMb!.Value));
        var off = EffectPlan.Build(new Profile { Space = new SpaceConfig { Amount = 0 }, Tone = new ToneConfig { Loudness = 0 } });
        Assert.Null(off.Reverb); Assert.Null(off.Virt); Assert.Null(off.LoudnessMb);
        Assert.True(EffectPlan.Build(P(new ToneConfig { Limiter = false, Bass = 100 })).PreampDb < 0f);
    }

    /// <summary>The narrower ranges the Android tests run against.</summary>
    private static DeviceCaps Phone(params (int, ParamCap)[] extra)
    {
        var m = DeviceCaps.Full.Reverb.ToDictionary(x => x.Key, x => x.Value);
        foreach (var (k, v) in new (int, ParamCap)[] { (0, new(true, -6000, 0)), (1, new(true, -4000, 0)), (2, new(true, 100, 7000)), (4, new(false, 0, 0)), (5, new(false, 0, 1)), (6, new(true, -6000, 0)), (7, new(true, 0, 65)) })
            m[k] = v;
        foreach (var (k, v) in extra) m[k] = v;
        return DeviceCaps.Full with { Reverb = m };
    }

    [Fact]
    public void ReverbStaysInsideNarrowerRanges()
    {
        var caps = Phone((2, new(true, 100, 4500)));
        foreach (var size in new[] { 0f, .5f, 1f })
            foreach (var decay in new[] { 0f, .5f, 1f })
                Assert.InRange(ReverbMath.ToParams(new ReverbControls(size, decay, .7f, 0f, .4f, .8f), 1f, caps).DecayMs, 300, 4500);
        var open = Phone((4, new(true, -9000, 1000)), (5, new(true, 0, 300)), (6, new(true, -9000, 2000)));
        var small = ReverbMath.ToParams(new ReverbControls(0f, .5f, .7f, 0f, .4f, .8f), 1f, open);
        var big = ReverbMath.ToParams(new ReverbControls(1f, .5f, .7f, 0f, .4f, .8f), 1f, open);
        Assert.True(big.DecayMs > small.DecayMs * 2);
        Near(1.6 / .6, (double)big.DecayMs / small.DecayMs, .1);
        Assert.True(big.Diffusion > small.Diffusion + 200 && big.Density > small.Density + 200);
        Assert.True(big.ReflectionsDelayMs > small.ReflectionsDelayMs && big.RoomHfMb < small.RoomHfMb);

        var hall = RoomPreset.Hall.Controls();
        var dry = ReverbMath.ToParams(hall with { Wet = 0f }, 1f, Phone());
        Assert.Equal((-6000, 0), (dry.ReverbMb, dry.RoomMb));
        var wet = ReverbMath.ToParams(hall with { Wet = 1f }, 1f, Phone());
        Assert.Equal(0, wet.ReverbMb); Assert.True(wet.RoomMb < dry.RoomMb);
        Assert.InRange(ReverbMath.ToParams(hall with { Wet = .5f }, 1f, Phone()).ReverbMb, -3500, -2500);
        var levels = new[] { 0f, .1f, .3f, .5f, .8f, 1f }.Select(w => ReverbMath.ToParams(hall with { Wet = w }, 1f, Phone()).ReverbMb).ToList();
        Assert.Equal(levels.Distinct().Order(), levels);

        var pre = ReverbMath.ToParams(hall with { PreDelay = 1f }, 1f, Phone());
        Assert.Equal(65, pre.ReverbDelayMs); Assert.DoesNotContain(7, pre.Unsupported);
        var fallback = Phone((4, new(true, -9000, 1000)), (5, new(true, 0, 300)), (6, new(true, -9000, 2000)), (7, new(false, 0, 0)));
        Assert.Equal(PreDelayMode.ReflectionsDelay, fallback.PreDelayMode);
        var a = ReverbMath.ToParams(hall with { PreDelay = 0f }, 1f, fallback);
        var b = ReverbMath.ToParams(hall with { PreDelay = 1f }, 1f, fallback);
        Assert.Contains(7, b.Unsupported); Assert.Equal(100, b.ReflectionsDelayMs - a.ReflectionsDelayMs);
        var none = Phone((7, new(true, 0, 0)), (5, new(false, 0, 0)));
        Assert.Equal(PreDelayMode.None, none.PreDelayMode);
        var u = ReverbMath.ToParams(hall, 1f, none).Unsupported;
        Assert.Contains(5, u); Assert.Contains(7, u);
    }

    [Fact]
    public void ARefusedVirtualizerModeFallsBackPerOutput()
    {
        var sp = VirtMath.ToParams(VirtMode.Auto, 1f, 1f, cls: DeviceClass.Speaker, routeKey: "speaker")!;
        Assert.False(sp.Binaural); Assert.False(sp.Auto);
        Assert.True(VirtMath.ToParams(VirtMode.Auto, 1f, 1f, cls: DeviceClass.Headphones, routeKey: "Bluetooth")!.Binaural);
        Assert.True(VirtSupport.Refuse("TRANSAURAL", "test-a")); Assert.False(VirtSupport.Refuse("TRANSAURAL", "test-a"));
        Assert.True(VirtMath.ToParams(VirtMode.Speaker, 1f, 1f, routeKey: "test-a")!.Auto);
        Assert.False(VirtMath.ToParams(VirtMode.Speaker, 1f, 1f, routeKey: "test-b")!.Auto);
    }
}
