namespace Tone.Core.Tests;

/// <summary>Assertions taken from the Kotlin unit tests: extra effects, scripts, plans, meters, spectrum, keys and diagnostics.</summary>
public class KotlinFxTests
{
    private const string A = "builtin:tape.eel", B = "builtin:air.eel", C = "builtin:vinyl.eel", D = "builtin:tremolo.eel";
    private const string Depth = LiveProgConfig.DepthId;

    private static readonly PeqBand[] Bands =
    [
        new(PeqType.Peak, 1000f, 6f, 2f), new(PeqType.LowShelf, 120f, -5f, .7f), new(PeqType.HighShelf, 6000f, 4f, .7f),
        new(PeqType.HighPass, 40f, 0f, .7f), new(PeqType.LowPass, 16000f, 0f, .7f), new(PeqType.Notch, 3000f, 0f, 4f),
    ];
    private static EqList<float> L(params float[] a) => a.ToEqList();
    private static readonly Profile Flat = new() { Tone = new ToneConfig { Shape = EqShape.Flat, Gains = L(new float[10]), Bass = 0, Loudness = 0 } };

    private static EffectsConfig Full() => new()
    {
        Parametric = new ParametricConfig(true, Bands.Append(new PeqBand(PeqType.Peak, 500f, 3f, 1f, PeqChannel.Left, false)).ToEqList()),
        Compander = new CompanderConfig { On = true, TimeConstant = .1f, Granularity = 3, Resolution = 1, Gains = L(.1f, .2f, .3f, -.4f, -.5f, 0f, 1f) },
        Tube = new TubeConfig(true, 6f), VirtualBass = new VirtualBassConfig(true, 40, 70), Loudness = new DynLoudnessConfig(true, 75, 60),
        Hearing = new HearingConfig(true, 80), EarSafety = new EarSafetyConfig(true, SafetyMode.AutoGuard, false, 90, 108, false),
        LiveProg = new LiveProgConfig { DepthOn = true, Values = new LiveProgConfig().Values.With(Depth, new EqMap<string, float>().With("strength", 500f)) },
        Reverb = new ReverbEngineConfig(5, true), Convolver = new ConvolverOptions(IrMode.MinimumPhase, true),
    };

    private static string Asset(string path) => File.ReadAllText(Path.Combine(Ref.Assets, path));
    private static string Script(string id) => Asset(Path.Combine("Liveprog", id["builtin:".Length..]));
    private static Profile Reload(Profile p) => ProfileJson.FromJson(ProfileJson.ToJson(p).ToJsonString());
    private static CapturePlan Plan(Profile p, FxEnv? env = null, FxStatusStore? status = null)
    {
        env ??= new FxEnv();
        return CapturePlan.Build(p, EffectPlan.Build(p, autoEq: env.AutoEq, ddc: env.Ddc), env, status: status ?? new FxStatusStore());
    }
    private static void Near(double expected, double actual, double tol) => Assert.InRange(actual, expected - tol, expected + tol);

    /// <summary>Gain in dB of a set of b0, b1, b2, a1, a2 sections.</summary>
    private static float Response(IEnumerable<IReadOnlyList<double>> sections, float f) => sections.Sum(k => Biquad.MagDb(k, f));

    [Fact]
    public void EffectsRoundTripAndBadValuesAreClamped()
    {
        var p = new Profile { Fx = Full() };
        Assert.Equal(p, Reload(p));
        var c = FxJson.FromJson(JsonNode.Parse("""{"peq":{"on":true,"bands":[{"type":"NOPE","f":5,"g":99,"q":0}]},"tube":{"drive":80},"vbass":{"cutoff":500},"reverb":{"preset":3}}""")!.AsObject());
        Assert.Equal(new PeqBand(PeqType.Peak, 20f, 15f, .1f), Assert.Single(c.Parametric.Bands));
        Assert.Equal((12f, 110, 0), (c.Tube.DriveDb, c.VirtualBass.CutoffHz, c.Reverb.Preset));
    }

    [Fact]
    public void ParametricSidesAndGraphicBands()
    {
        var c = new ParametricConfig(true, [new PeqBand(PeqType.Peak, 1000f, 9f, 1f, PeqChannel.Left)]);
        Near(9f, Parametric.ResponseDb(c, 1000f, true), .3);
        Assert.Equal(0f, Parametric.ResponseDb(c, 1000f, false));
        var g = EqMath.ShapeGains(EqShape.V, 100);
        var peaks = new ParametricConfig(true, Parametric.FromGraphic(g));
        Assert.Equal(10, peaks.Bands.Count);
        for (var i = 0; i < 10; i++) Near(g[i], Parametric.ResponseDb(peaks, EqMath.Freqs[i], true), .25);
    }

    [Fact]
    public void ExactFiltersTakeTheirLayerOutOfTheGraphicEq()
    {
        var p = Flat with { Fx = new EffectsConfig { Parametric = new ParametricConfig(true, [new PeqBand(GainDb: 8f)]) } };
        var system = EffectPlan.Build(p);
        Assert.True(system.EqStageOn && system.DpOn);
        Assert.True(system.EqGains.Max() > 4f);
        var c = Plan(p);
        Assert.Null(c.GraphicEq);
        Assert.Single(c.Fx.Left); Assert.Single(c.Fx.Right); Assert.True(c.Fx.Parametric);
        var off = Plan(p with { Switches = p.Switches with { Tone = false } });
        Assert.Empty(off.Fx.Left); Assert.Null(off.GraphicEq);

        var auto = new AutoEqProfile("x", "y", "z", -6f, [new ParamFilter(FilterType.Pk, 3000f, 6f, 5f), new ParamFilter(FilterType.Pk, 100f, 2f, 1f, false)]);
        var a = Plan(Flat, new FxEnv(AutoEq: auto));
        Assert.Null(a.GraphicEq);
        Assert.Single(a.Fx.Left);
        Near(-6f, a.GainLeftDb, .01);
        var bass = Plan(Flat with { Tone = Flat.Tone with { Bass = 60 } }, new FxEnv(AutoEq: auto));
        Assert.NotNull(bass.GraphicEq);
        Assert.Single(bass.Fx.Left);
    }

    [Fact]
    public void DdcUsesTheEngineWhenTheFileAllows()
    {
        var text = Asset(Path.Combine("DDC", "Butterworth.vdc"));
        var d = DdcParser.Parse("Butterworth", text)!;
        Assert.Equal(text, d.Text);
        var p = Flat with { Tone = Flat.Tone with { Ddc = d } };
        Assert.Equal(text, Plan(p).Fx.Ddc);
        Assert.Null(Plan(p).GraphicEq);
        var curveOnly = Plan(Flat with { Tone = Flat.Tone with { Ddc = d with { Text = "" } } });
        Assert.Null(curveOnly.Fx.Ddc); Assert.NotNull(curveOnly.GraphicEq);
        var status = new FxStatusStore();
        status.Block(FxId.Ddc, text.GetHashCode(), "refused");
        var blocked = Plan(p, status: status);
        Assert.Null(blocked.Fx.Ddc); Assert.NotNull(blocked.GraphicEq);
        foreach (var f in Directory.GetFiles(Path.Combine(Ref.Assets, "DDC"))) Assert.NotEmpty(DdcParser.Parse(f, File.ReadAllText(f))!.Text);
        var saved = new Dictionary<string, DdcAssign> { ["k"] = new("k", "Phones", DdcParser.Parse("mh750", Asset(Path.Combine("DDC", "mh750.vdc")))!) };
        Assert.Equal(saved["k"].Data, DdcStore.FromJson(DdcStore.ToJson(saved))["k"].Data);
    }

    [Fact]
    public void SwitchesDecideWhatReachesTheEngine()
    {
        var env = new FxEnv(Scripts: new Dictionary<string, string> { [Depth] = Script(Depth) }, Hearing: new HearingResult(L(4, 4, 4, 4, 4), L(0, 0, 0, 0, 0)));
        var p = Flat with { Fx = Full() };
        var c = Plan(p, env);
        Assert.Equal(6f, c.Fx.Tube); Near(.4, c.Fx.VirtualBass!.Strength, 1e-6); Assert.NotNull(c.Fx.Compander);
        Near(.6, c.Fx.Loudness!.Strength, 1e-9); Assert.True(c.Fx.Hearing); Assert.True(c.Fx.Safety!.AutoGuard);
        Assert.Equal(5, c.Fx.ReverbPreset);
        Assert.Null(c.Session?.Reverb);
        Assert.Contains("strength = 500.00;", c.Fx.Scripts[0].Text);
        var noTone = Plan(p with { Switches = p.Switches with { Tone = false, Reverb = false } }, env).Fx;
        Assert.Null(noTone.Tube); Assert.Null(noTone.Compander); Assert.Null(noTone.Loudness); Assert.False(noTone.Hearing);
        Assert.Null(noTone.ReverbPreset);
        Assert.NotNull(noTone.Safety); Assert.Single(noTone.Scripts);
        var speaker = Plan(p, env with { Speaker = true }).Fx;
        Assert.False(speaker.Hearing); Assert.False(speaker.Safety!.Paused);
        Assert.True(Plan(p, env with { Hearing = null }).Fx.Notes.ContainsKey(FxId.Hearing));
        Assert.True(Plan(p, env with { Scripts = new Dictionary<string, string>() }).Fx.ScriptNotes.ContainsKey(Depth));
        Assert.Equal(new FxPlan(), Plan(Flat).Fx);
    }

    [Fact]
    public void ScriptParametersAreReadAndWritten()
    {
        const string text = "desc: Test\nwidth:2<0,6,0.5>Width\nmode:1<0,2,1{Off, Soft, Hard}>Mode\nplain:5<0,10>Plain\n@init\nwidth = 2;\nmode = 1;\nplain = 5.0;\nmywidth = 9;\n@sample\n";
        var s = EelParser.Parse(text);
        Assert.Equal("Test", s.Description);
        Assert.Equal(["width", "mode", "plain"], s.Params.Select(x => x.Key));
        Assert.Equal(["Off", "Soft", "Hard"], s.Params[1].Options);
        Assert.Equal(.1f, s.Params[2].Step);
        var o = EelParser.Apply(text, new Dictionary<string, float> { ["width"] = 40f, ["mode"] = 2f, ["absent"] = 1f });
        Assert.Contains("width = 6.00;", o); Assert.Contains("mode = 2;", o); Assert.Contains("mywidth = 9;", o);
        Assert.Equal(text, EelParser.Apply(text, new Dictionary<string, float>()));
    }

    [Fact]
    public void BundledScriptsAreListedAndParse()
    {
        var files = Directory.GetFiles(Path.Combine(Ref.Assets, "Liveprog")).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(files, EelCatalog.All.Select(x => x.File).Order(StringComparer.Ordinal).ToList());
        foreach (var f in EelCatalog.All)
        {
            var text = Asset(Path.Combine("Liveprog", f.File));
            Assert.True(text.Contains("@init") && text.Contains("@sample"), f.File);
            Assert.DoesNotContain("All commercial rights reserved", text);
            foreach (var x in EelParser.Parse(text).Params) Assert.InRange(x.Value, x.Min, x.Max);
            Assert.True(f.Hidden || EelCatalog.Groups.Contains(f.Group), f.File);
        }
        Assert.Equal("strength", Assert.Single(EelParser.Parse(Script(Depth)).Params).Key);
    }

    [Fact]
    public void TheNewScriptsOfferTheirParameters()
    {
        var wanted = new Dictionary<string, string>
        {
            ["deesser"] = "amount frequency sensitivity", ["bassMono"] = "cutoff", ["transient"] = "attack sustain", ["tape"] = "drive wobble tone",
            ["vinyl"] = "crackle wobble wear", ["rotate8d"] = "speed depth direction", ["tremolo"] = "rate depth mode shape", ["air"] = "amount frequency",
        };
        foreach (var (file, keys) in wanted)
        {
            var text = Script($"builtin:{file}.eel");
            var ps = EelParser.Parse(text).Params;
            Assert.Equal(keys.Split(' '), ps.Select(x => x.Key));
            Assert.All(ps, x => Assert.Equal(x.Default!.Value, x.Value));
            Assert.True(text.Contains("author: Ali") && text.Contains("GPL-3.0"), file);
        }
    }

    [Fact]
    public void OldScriptSettingsMigrateToTheStack()
    {
        static LiveProgConfig Old(bool on, string script, string? picked)
        {
            var o = new JsonObject { ["on"] = on, ["script"] = script, ["values"] = new JsonObject { [A] = new JsonObject { ["drive"] = 80.0 } } };
            if (picked != null) o["picked"] = picked;
            return FxJson.FromJson(JsonNode.Parse(new JsonObject { ["liveprog"] = o }.ToJsonString())!.AsObject()).LiveProg;
        }
        var l = Old(true, Depth, A);
        Assert.True(l.DepthOn); Assert.Equal([new ScriptRef(A, false)], l.Stack); Assert.False(l.ScriptsOn);
        Assert.Equal([KeyValuePair.Create(0, Depth)], l.Slots());
        Assert.Equal(80f, l.Values[A]["drive"]);
        foreach (var picked in new[] { A, null })
        {
            var running = Old(true, A, picked);
            Assert.False(running.DepthOn); Assert.Equal([new ScriptRef(A)], running.Stack); Assert.True(running.ScriptsOn);
            Assert.Equal([KeyValuePair.Create(1, A)], running.Slots());
        }
        foreach (var chosen in new[] { Old(false, A, A), Old(false, A, null), Old(false, Depth, A) })
        {
            Assert.False(chosen.DepthOn); Assert.Equal([new ScriptRef(A, false)], chosen.Stack); Assert.Empty(chosen.Slots());
            Assert.Equal([KeyValuePair.Create(1, A)], chosen.Scripts(true).Slots());
        }
        static LiveProgConfig Read(string json) => FxJson.FromJson(JsonNode.Parse(json)!.AsObject()).LiveProg;
        Assert.Equal(new LiveProgConfig(), Read("""{"liveprog":{"on":false,"script":"","picked":""}}"""));
        Assert.Equal(new LiveProgConfig { DepthOn = true }, Read($$$"""{"liveprog":{"on":true,"script":"{{{Depth}}}"}}"""));
        Assert.Equal(new LiveProgConfig(), FxJson.FromJson(null).LiveProg);
    }

    [Fact]
    public void TheStackHoldsThreeAndKeepsOrderAndValues()
    {
        var full = new LiveProgConfig().Add(A).Add(B).Add(A).Add(Depth).Add("").Add(C);
        Assert.Equal([A, B, C], full.Stack.Select(x => x.Id)); Assert.True(full.Full);
        Assert.Equal(full, full.Add(D));
        Assert.Equal([A, C, D], full.Remove(B).Add(D).Stack.Select(x => x.Id));

        var values = new LiveProgConfig().Values.With(A, new EqMap<string, float>().With("drive", 80f)).With(B, new EqMap<string, float>().With("amount", 10f));
        var l = new LiveProgConfig { Values = values }.Add(A).Add(B).Add(C);
        var moved = l.Move(C, -1);
        Assert.Equal([A, C, B], moved.Stack.Select(x => x.Id));
        Assert.Equal(l.Values, moved.Values);
        Assert.Equal([A, C, B], moved.Slots().Select(x => x.Value));
        Assert.Equal(l, l.Move(A, -1)); Assert.Equal(l, l.Move(C, 1)); Assert.Equal(l, l.Move(D, 1));
        Assert.Equal([2, 3], l.Enable(A, false).Slots().Select(x => x.Key));
        Assert.Equal(l.Values, l.Remove(A).Add(A).Values);
        var off = l.Enable(B, false).Scripts(false);
        Assert.Empty(off.Slots());
        Assert.Equal([1, 3], off.Scripts(true).Slots().Select(x => x.Key));
        Assert.Equal([0], off.Depth(true).Slots().Select(x => x.Key));
        var p = new Profile { Fx = new EffectsConfig { LiveProg = l.Enable(A, false).Depth(true).Scripts(false) } };
        Assert.Equal(p, Reload(p));
    }

    [Fact]
    public void AnErrorBelongsToItsScriptAlone()
    {
        var l = new LiveProgConfig { Values = new LiveProgConfig().Values.With(A, new EqMap<string, float>().With("drive", 80f)) }.Add(A).Add(B).Add(C).Depth(true);
        var p = new Profile { Fx = new EffectsConfig { LiveProg = l } };
        static FxEnv Env(params string[] ids) => new(Scripts: ids.ToDictionary(x => x, Script));
        var status = new FxStatusStore();
        var good = Plan(p, Env(Depth, A, B, C), status).Fx;
        Assert.Equal([0, 1, 2, 3], good.Scripts.Keys.Order());
        Assert.Contains("drive = 80;", good.Scripts[1].Text);
        status.BlockScript(B, good.Scripts[2].Text.GetHashCode(), "syntax error");
        var bad = Plan(p, Env(Depth, A, B, C), status).Fx;
        Assert.Equal([0, 1, 3], bad.Scripts.Keys.Order());
        Assert.Equal((B, new FxState.Failed("syntax error")), (bad.ScriptNotes.Single().Key, (FxState.Failed)bad.ScriptNotes.Single().Value));
        Assert.All(bad.Scripts.Keys, slot => Assert.Equal(good.Scripts[slot], bad.Scripts[slot]));
        Assert.Equal([B, C], Plan(p, Env(Depth, A, B), status).Fx.ScriptNotes.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ThePipelineNamesScriptsAndFollowsProcessingOrder()
    {
        static List<(string, bool)> Scripts(LiveProgConfig l) =>
            PipelineStages.Build(new Profile { Fx = new EffectsConfig { LiveProg = l } }, true, true, false, null, false, false)
                .Where(x => x.Name is "Depth" or "Script" or "Tape" or "Air" or "mine").Select(x => (x.Name, x.On)).ToList();
        Assert.Equal([("Script", false)], Scripts(new LiveProgConfig()));
        Assert.Equal([("Depth", true), ("Tape", true), ("mine", true)], Scripts(new LiveProgConfig().Add(A).Add(B).Add("user:mine.eel").Enable(B, false).Depth(true)));
        Assert.Equal([("Script", false)], Scripts(new LiveProgConfig().Add(A).Scripts(false)));

        static List<string> Names(Profile p, bool captured) => PipelineStages.Build(p, true, captured, true, null, true, false).Select(x => x.Name).ToList();
        string[] order = ["Balance", "AutoEQ", "Param EQ", "Hearing", "Tube", "Compander", "V. bass", "DDC", "EQ", "Convolver", "Script", "Crossfeed", "Widen", "Studio",
            "Vol. loud", "Ear safety", "Limit", "Dynamics", "Reverb", "Virtual"];
        Assert.Equal(order, Names(new Profile(), true).Where(order.Contains));
        var system = Names(new Profile(), false);
        foreach (var n in new[] { "Tube", "Compander", "Script", "Ear safety", "Convolver" }) Assert.DoesNotContain(n, system);
        Assert.Contains("Depth", Names(new Profile { Fx = new EffectsConfig { LiveProg = new LiveProgConfig().Depth(true) } }, true));

        Assert.Equal("Surround, wide", Convolvers.Label("builtin:CorredHRTF_Surround2.wav"));
        Assert.Equal("Church", Convolvers.Label("builtin:Church.flac"));
        Assert.Equal("my room", Convolvers.Label("user:my room.wav"));
    }

    [Fact]
    public void HearingThresholdsTonesAndFilters()
    {
        var s = new HearingStaircase();
        for (var guard = 0; !s.Done && guard < 500; guard++) s.Answer(s.LevelDb >= (s.RightEar ? -42f : -48f));
        Assert.True(s.Done);
        var r = s.Result();
        Assert.Equal(L(0, 0, 0, 0, 0), r.Left); Assert.Equal(L(6, 6, 6, 6, 6), r.Right);
        foreach (var answer in new[] { true, false })
        {
            var x = new HearingStaircase();
            for (var n = 0; !x.Done && n < 500; n++) { Assert.InRange(x.LevelDb, Hearing.MinDb, Hearing.MaxDb); x.Answer(answer); }
            Assert.True(x.Done);
        }
        var skipped = new HearingStaircase();
        for (var i = 0; i < 10; i++) skipped.Skip();
        Assert.True(skipped.Done); Assert.Equal(L(0, 0, 0, 0, 0), skipped.Result().Left);

        var t = new HearingTone { LevelDb = 20f, RightEar = true };
        var buf = new float[48000 * 2];
        t.Fill(buf, 48000);
        var ceiling = (float)Math.Pow(10, Hearing.MaxDb / 20.0);
        Assert.All(buf, x => Assert.True(Math.Abs(x) <= ceiling + 1e-6f));
        Assert.Equal(0f, buf[1]);
        Assert.All(Enumerable.Range(0, 48000), i => Assert.Equal(0f, buf[2 * i]));

        var ears = new HearingResult(L(0, 0, 0, 8, 8), L(0, 8, 0, 0, 0));
        var (left, right) = Hearing.Filters(ears, 1f);
        Assert.True(Response(left, 4000f) - Response(right, 4000f) > 4f && Response(right, 1000f) - Response(left, 1000f) > 4f);
        foreach (var f in new[] { 250f, 1000f, 4000f, 5600f, 8000f }) Assert.True(Response(left, f) < .1f && Response(right, f) < .1f, $"{f}");
        var saved = HearingStore.FromJson(HearingStore.ToJson(new Dictionary<string, HearingResult> { ["a"] = ears }));
        Assert.Equal(ears, saved["a"]);
    }

    [Fact]
    public void DoseVolumeAndImpulseResponses()
    {
        Near(1, DoseMath.Fraction(40 * 3600.0, 80f), 1e-9);
        Near(1, DoseMath.Fraction(20 * 3600.0, 83.0103f), 1e-4);
        Assert.Equal(0.0, DoseMath.Fraction(3600, 59.9f));
        var log = new DoseLog();
        for (var i = 0; i < 3600; i++) log.Add(100, 1, 89f);
        Near(20, log.Snapshot(100).WeekPercent, .2);
        Assert.Equal(60, log.Snapshot(100).TodayMinutes);
        Near(20, DoseLog.FromJson(log.ToJson()).Snapshot(106).WeekPercent, .2);
        Assert.Equal(0f, log.Snapshot(107).WeekPercent);
        Assert.Equal((0.0, 0.0), VolumeMath.Attenuation(15, 15, 0f));
        Assert.Equal((20.0, 20.0), VolumeMath.Attenuation(8, 15, -20f));
        Assert.Equal((45.0, 60.0), VolumeMath.Attenuation(1, 15, -60f));
        Assert.Equal((0.0, 90.0), VolumeMath.Attenuation(0, 15, -60f));
        Near(20, VolumeMath.Attenuation(5, 10, float.NaN).Loudness, 1e-9);
        var ir = new float[200]; ir[0] = 4f; ir[1] = 1f;
        IrNorm.Normalise(ir, 2, 100);
        Near(1, ir[0], 1e-4); Near(.25, ir[1], 1e-4);
        Assert.Equal(1f, IrNorm.Normalise(new float[10], 1, 10));
    }

    [Fact]
    public void PlanMapsSwitchesGainsAndTheSession()
    {
        var flat = new ToneConfig { Shape = EqShape.Flat, Gains = L(new float[10]), Bass = 0, Loudness = 0, Limiter = false };
        var quiet = new Switches(Reverb: false, Virtualizer: false);
        var unity = Plan(new Profile { Tone = flat, Switches = quiet });
        Assert.Null(unity.GraphicEq); Assert.Null(unity.Session); Assert.Null(unity.CrossfeedMode); Assert.Null(unity.Widen); Assert.Null(unity.ConvolverFile);
        Assert.Equal((0f, 0f, 0f), (unity.GainLeftDb, unity.GainRightDb, unity.PostGainDb));
        Assert.Equal(CapturePlan.OpenThresholdDb, unity.LimiterThresholdDb); Assert.False(unity.TruePeak);

        var p = new Profile { Tone = flat with { Shape = EqShape.V, Gains = EqMath.ShapeGains(EqShape.V, 100), Bass = 50, Warmth = 40, Loudness = 40, Limiter = true, Balance = 50 }, Switches = quiet };
        var e = EffectPlan.Build(p);
        var c = Plan(p);
        var nodes = c.GraphicEq!["GraphicEQ: ".Length..].Split(';', StringSplitOptions.RemoveEmptyEntries).Where(x => x.Trim().Length > 0)
            .Select(x => x.Trim().Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList();
        Assert.Equal(Grid.N, nodes.Count);
        for (var i = 0; i < Grid.N; i++) Near(e.EqGains[i] + e.PostGains[i], nodes[i][1], .006);
        Near(4, c.PostGainDb, .01);
        Assert.True(c.TruePeak); Assert.Equal(e.LimiterCfg.ThresholdDb, c.LimiterThresholdDb);
        Assert.Equal(e.InputGainsDb[0], c.GainLeftDb); Assert.True(c.GainLeftDb < c.GainRightDb);

        var cfx = new CaptureFx(3, 70, "builtin:Church.flac", -2.5f, true);
        var off = Plan(new Profile { Tone = flat, Switches = quiet, Capture = cfx });
        Assert.Null(off.CrossfeedMode); Assert.Null(off.Widen); Assert.Null(off.ConvolverFile);
        var on = Plan(new Profile { Tone = flat, Switches = quiet with { Crossfeed = true, Widen = true, Convolver = true }, Capture = cfx });
        Assert.Equal((3, 70, "builtin:Church.flac"), (on.CrossfeedMode!.Value, on.Widen!.Value, on.ConvolverFile));
        Assert.Equal((-2.5f, -2.5f), (on.GainLeftDb, on.GainRightDb));

        var s = Plan(new Profile { Tone = flat with { Night = true } }).Session!;
        Assert.True(s.Limiter); Assert.NotNull(s.Reverb); Assert.True(s.Mbc.On);
        Assert.False(s.EqStageOn); Assert.False(s.PostStageOn); Assert.Null(s.LoudnessMb);
        Assert.All(s.InputGainsDb, x => Assert.Equal(0f, x));
    }

    [Fact]
    public void MetersAndCompareGain()
    {
        var m = new MeterMath();
        float[] none = [0f, 0f];
        var s = m.Update(1000, none, [1.2f, 0f], none, 0f, 0);
        Assert.Equal([true, false], s.Clip);
        Near(1.58, s.ExcessDb, .02);
        s = m.Update(2400, none, [.1f, .1f], none, 0f, 0);
        Assert.True(s.Clip[0]); Near(1.58, s.Hold[0], .02); Near(-20, s.Hold[1], .01);
        s = m.Update(2600, none, [.1f, .1f], none, 0f, 0);
        Assert.False(s.Clip[0]); Near(-20, s.Hold[0], .01);
        m.Reset();
        Assert.Equal(0f, m.Update(2700, none, none, none, 0f, 0).ExcessDb);
        Near(2, BlockMath.CompareGain(.04f, .01f, .25f), 1e-4);
        Near(.5, BlockMath.CompareGain(.01f, .04f, .9f), 1e-4);
        Near(1.25, BlockMath.CompareGain(1f, .01f, .8f), 1e-4);
        Assert.Equal(1f, BlockMath.CompareGain(0f, 0f, 0f));
    }

    private static CaptureRules.Verdict Run(long now, long? block = null, long? signal = null, long[]? active = null, long? lastPlayed = null, long? seen = null) =>
        CaptureRules.Check(new CaptureRules.Run(now, 1000, block ?? now, signal ?? now, seen ?? now, active ?? [], lastPlayed));

    [Fact]
    public void CaptureRulesAllowPausesAndCatchStalls()
    {
        Assert.Equal(CaptureRules.Verdict.Keep, Run(40_000, signal: 10_000, lastPlayed: 10_000));
        Assert.Equal(CaptureRules.Verdict.Idle, Run(55_000, signal: 10_000, lastPlayed: 10_000));
        Assert.Equal(CaptureRules.Verdict.Keep, Run(30_000, block: 10_000, signal: 10_000, lastPlayed: 10_000));
        Assert.Equal(CaptureRules.Verdict.Keep, Run(30_500, block: 10_000, signal: 10_000, active: [30_000], lastPlayed: 30_500));
        Assert.Equal(CaptureRules.Verdict.Keep, Run(20_000, block: 15_000, signal: 15_000, active: [5_000], lastPlayed: 20_000, seen: 16_000));
        Assert.Equal(CaptureRules.Verdict.Stall, Run(20_000, block: 15_000, signal: 15_000, active: [5_000], lastPlayed: 20_000));
        Assert.Equal(CaptureRules.Verdict.Silent, Run(9_000, signal: 1_000, active: [1_200], lastPlayed: 9_000));
        Assert.Equal(CaptureRules.Verdict.Silent, Run(40_000, signal: 10_000, active: [30_000], lastPlayed: 40_000));
        Assert.Equal(CaptureRules.Verdict.Keep, Run(40_000, signal: 29_500, active: [30_000], lastPlayed: 40_000));
        Assert.True(CaptureRules.StillPlaying(null, 100));
        Assert.False(CaptureRules.StillPlaying(1_000, 900));
        Assert.False(CaptureRules.StillPlaying(1_000, 1_300));
        Assert.True(CaptureRules.StillPlaying(1_000, 1_500));
        Assert.Contains("x.beta", new LogEntry(0, 1, "com.x.beta", "skip", "r").Line());
    }

    [Fact]
    public void SpectrumBandsAndSmoothing()
    {
        const float rate = 48000f;
        var fft = new SpectrumFft(4096);
        float[] Sine(float hz, float amp) => Enumerable.Range(0, 4096).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / rate))).ToArray();
        float[] Map(float[] mags, float binHz) { var o = new float[SpectrumBands.Count]; SpectrumBands.Map(mags, binHz, o); return o; }
        foreach (var hz in new[] { 60f, 250f, 1000f, 5000f, 12000f })
        {
            var o = Map(fft.Analyze(Sine(hz, .1f)), rate / 4096);
            var top = Array.IndexOf(o, o.Max());
            Assert.InRange(top, SpectrumBands.BandOf(hz) - 1, SpectrumBands.BandOf(hz) + 1);
            Assert.True(o[top] > .5f);
        }
        Near(1, fft.Analyze(Sine(100 * rate / 4096, 1f))[100], .02);
        Assert.All(Map(fft.Analyze(new float[4096]), rate / 4096), x => Assert.Equal(0f, x));
        Assert.All(Map(Enumerable.Repeat(.1f, 2049).ToArray(), rate / 4096), x => Assert.True(x > 0f));

        var s = new SpectrumSmoother(1);
        for (var i = 0; i < 30; i++) s.Step([1f], .016f, 5);
        for (var i = 0; i < 30; i++) s.Step([0f], .016f, 5);
        Assert.True(s.Peak[0] > s.Level[0] + .3f);
        for (var i = 0; i < 600; i++) s.Step([0f], .016f, 5);
        Assert.False(s.Step([0f], .016f, 5));
    }

    [Fact]
    public void GraphHitTestingDraggingAndShapes()
    {
        float[] xs = [100f, 130f, 300f], ys = [50f, 50f, 50f];
        Assert.Equal(0, GraphMath.Hit(xs, ys, 110f, 60f, 22f));
        Assert.Equal(1, GraphMath.Hit(xs, ys, 118f, 50f, 22f));
        Assert.Equal(2, GraphMath.Hit(xs, ys, 322f, 72f, 22f));
        Assert.Equal(-1, GraphMath.Hit(xs, ys, 323f, 50f, 22f));
        Assert.Equal(-1, GraphMath.Hit(xs, ys, 100f, 90f, 22f));
        Near(0, GraphMath.XFraction(20f), 1e-6);
        Near(1, GraphMath.XFraction(20000f), 1e-6);
        Near(1000, GraphMath.FreqAt(GraphMath.XFraction(1000f)), .5);
        Assert.Equal(.5f, GraphMath.YFraction(0f, 15f));
        Near(6, GraphMath.DbAt(GraphMath.YFraction(6f, 15f), 15f), 1e-4);
        Assert.Equal(5f, GraphMath.DragGain(3f, 1f, 3f));
        Assert.Equal(3f, GraphMath.DragGain(3f, -7f, -7f));
        Assert.Equal(3.5f, GraphMath.DragGain(3f, 0f, .6f));
        Assert.Equal(EqMath.MaxDb, GraphMath.DragGain(10f, 0f, 9f));
        Assert.Equal(-EqMath.MaxDb, GraphMath.DragGain(-10f, 0f, -9f));
        var p = GraphMath.Points(Enumerable.Range(0, 10).Select(i => (float)i).ToList());
        Assert.Equal((10, 1000f, 5f), (p.Count, p[5].Freq, p[5].GainDb)); Assert.Null(p[5].Q);
        var total = Enumerable.Range(0, Grid.N).Select(i => (float)i).ToArray();
        Near(total[17], GraphMath.ResponseAt(total, 1000f), 1e-4);
        Assert.Equal(total[0], GraphMath.ResponseAt(total, 10f));
        Assert.Equal(total[Grid.N - 1], GraphMath.ResponseAt(total, 19000f));
        Assert.Equal(15f, GraphMath.Range([-12f, 6f]));
        Assert.Equal(24f, GraphMath.Range([-18f]));
        for (var shape = 0; shape < HeroShapes.Names.Count(); shape++)
            for (var i = 0; i < 192; i++)
                Assert.InRange(HeroShapes.Radius(shape, i * (2 * MathF.PI / 192), 3f, 1f), .7001f, 1.2999f);
    }

    [Fact]
    public void AmountBarsAndGamepad()
    {
        Assert.Equal(0, VizMath.AmountAt(-20f, 300f));
        Assert.Equal(50, VizMath.AmountAt(150f, 300f));
        Assert.Equal(100, VizMath.AmountAt(320f, 300f));
        Assert.Equal(0, VizMath.AmountAt(10f, 0f));
        Assert.Equal(0, VizMath.Step(1, -1));
        Assert.Equal(100, VizMath.Step(99, 1));
        Assert.Equal(37, VizMath.Step(35, 1));
        Assert.Equal(1f, VizMath.BarAlpha(0, 36, 50)); Assert.Equal(1f, VizMath.BarAlpha(17, 36, 50));
        Near(.2, VizMath.BarAlpha(18, 36, 50), 1e-4); Near(.2, VizMath.BarAlpha(0, 36, 0), 1e-4);
        Assert.Equal(100f, VizMath.BarHeight(1f, true, 100f, 5f));
        Assert.Equal(5f, VizMath.BarHeight(0f, true, 100f, 5f));
        Assert.Equal(5f, VizMath.BarHeight(1f, false, 100f, 5f));
        Assert.Equal(0, VizMath.Band(0, 36, 56));
        Assert.Equal(54, VizMath.Band(35, 36, 56));

        Assert.Equal(PadAction.Activate, GamepadKeys.Action(PadKey.A));
        Assert.Equal(PadAction.Back, GamepadKeys.Action(PadKey.B));
        Assert.Equal(PadAction.PrevTab, GamepadKeys.Action(PadKey.L1));
        Assert.Equal(PadAction.NextTab, GamepadKeys.Action(PadKey.R1));
        Assert.Equal(PadAction.HoldOriginal, GamepadKeys.Action(PadKey.X));
        Assert.Null(GamepadKeys.Action(PadKey.DpadLeft));
        int[] order = [0, 2, 1, 3];
        Assert.Equal(2, GamepadKeys.Tab(order, 0, 1));
        Assert.Equal(3, GamepadKeys.Tab(order, 0, -1));
        Assert.Equal(0, GamepadKeys.Tab(order, 3, 1));
        Assert.Equal(GraphKey.Enter, GamepadKeys.Graph(false, PadKey.DpadCenter));
        foreach (var k in new[] { PadKey.DpadLeft, PadKey.DpadUp, PadKey.Back }) Assert.Equal(GraphKey.Pass, GamepadKeys.Graph(false, k));
        Assert.Equal(GraphKey.PrevPoint, GamepadKeys.Graph(true, PadKey.DpadLeft));
        Assert.Equal(GraphKey.NextPoint, GamepadKeys.Graph(true, PadKey.DpadRight));
        Assert.Equal(GraphKey.GainUp, GamepadKeys.Graph(true, PadKey.DpadUp));
        Assert.Equal(GraphKey.GainDown, GamepadKeys.Graph(true, PadKey.DpadDown));
        Assert.Equal(GraphKey.Leave, GamepadKeys.Graph(true, PadKey.Back));
        Assert.Equal(GraphKey.Leave, GamepadKeys.Graph(true, PadKey.B));
        Assert.Equal(GraphKey.FreqDown, GamepadKeys.Parametric(true, PadKey.DpadLeft));
        Assert.Equal(GraphKey.GainUp, GamepadKeys.Parametric(true, PadKey.DpadUp));
        Assert.Equal(GraphKey.Wider, GamepadKeys.Parametric(true, PadKey.R2));
        Assert.Equal(GraphKey.NextPoint, GamepadKeys.Parametric(true, PadKey.Y));
        Assert.Equal(GraphKey.Leave, GamepadKeys.Parametric(true, PadKey.B));
        Assert.Equal(GraphKey.Pass, GamepadKeys.Parametric(false, PadKey.DpadLeft));
    }

    [Fact]
    public void DiagnosticsMappedValuesDiffAndRecords()
    {
        var p = new Profile
        {
            Space = new SpaceConfig { Controls = RoomPreset.Hall.Controls() with { Decay = .72f }, Amount = 100, PresetId = null },
            Tone = new ToneConfig { Bass = 50 },
        };
        var m = JsonNode.Parse(DiagJson.Mapped(p).ToJsonString())!;
        Assert.Equal(ReverbMath.EffectiveDecayMs(p.Space.Controls), m["reverb"]!["decayMs"].I());
        Assert.Equal(Grid.N, m["eqBands"]!.AsArray().Count);
        var b0 = m["eqBands"]![0]!;
        Near(20, b0["hz"].D(), .01);
        Near(b0["userDb"].D() + b0["bassShelfDb"].D(), b0["appliedDb"].D(), .01);
        Assert.True(m["limiter"]!["enabled"].B());
        Assert.Equal(72, JsonNode.Parse(DiagJson.Ui(p).ToJsonString())!["sliderPercent"]!["decay"].I());
        var off = DiagJson.Mapped(new Profile { Space = new SpaceConfig { Amount = 0 }, Tone = new ToneConfig { Loudness = 0 } });
        foreach (var k in new[] { "reverb", "virtualizer", "loudnessMb" }) Assert.Equal("off", off[k].S());

        var a = new Profile();
        var changed = a with { Space = a.Space with { Controls = a.Space.Controls with { Decay = .9f }, PresetId = null } };
        var d = ChangeDiff.Describe(a, changed, DeviceClass.Headphones);
        Assert.Contains(d, x => x.Contains("ui controls.decay"));
        Assert.Contains(d, x => x.Contains("mapped reverb.decayMs"));
        Assert.Empty(ChangeDiff.Describe(a, a, DeviceClass.Headphones));

        Assert.True(Diag.Same(1, 1.04)); Assert.False(Diag.Same(1, 1.5));
        var r = new WriteRecord(0, 3, 10, "p", "Reverb", "decayTime", "2600", "0", "2000", true);
        Assert.Contains("MISMATCH", r.Line()); Assert.True(r.ToJson()["mismatch"].B());
        var before = Diag.WriteRecords().Count;
        Diag.Record(new WriteRecord(1, 0, 7, "p", "Reverb", "decayTime", "9000", "-4", "n/a", false));
        Assert.Equal(before + 1, Diag.WriteRecords().Count);
        Assert.Contains(ReassertLog.Entries, x => x.Kind == "rejected" && x.Reason.Contains("decayTime = 9000 -> code -4"));

        byte[] wave = Enumerable.Range(0, 1024).Select(i => (byte)(int)(128 + 40 * Math.Sin(i * .2))).ToArray();
        var fft = new sbyte[1024];
        fft[40] = 100;
        var f = Viz.Measure(wave, fft, 48000);
        Assert.InRange(f.RmsDb, -20f, -5f);
        Near(20 * 24000f / 512f, f.Centroid, 5);
        Assert.True(Viz.Measure(Enumerable.Repeat((byte)128, 1024).ToArray(), fft, 48000).RmsDb < -60f);
        var sc = new SelfCheckResult("Reverb", -30, -26.5, 2000, 1800, 40, "");
        Near(3.5, sc.DeltaDb!.Value, 1e-9); Near(-200, sc.DeltaHz!.Value, 1e-9);
        Assert.Null(new SelfCheckResult("x", null, -1, null, null, 0, "").DeltaDb);
    }
}
