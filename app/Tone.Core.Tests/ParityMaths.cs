using static Tone.Core.Tests.Ref;

namespace Tone.Core.Tests;

public class ParityMaths
{
    private static readonly JsonObject R = Load("maths");
    private static readonly float[] Probe = [20f, 55f, 200f, 997f, 3150f, 9000f, 16000f, 21000f];
    private static E Kotlin<E>(string name) where E : struct, Enum => J.EnumOr(name, (E)(object)(-1));

    [Fact]
    public void Biquads()
    {
        var n = 0;
        foreach (var c in R["biquad"].Objects())
        {
            var fs = c["fs"].D();
            var k = Biquad.Coeffs(Kotlin<FilterType>(c["t"].S()), c["fc"].F(), c["g"].F(), c["q"].F(), fs);
            Same(c["k"], Arr(k), $"biquad {n}.k");
            Same(c["mag"], Arr(Probe.Select(f => Biquad.MagDb(k, f, fs))), $"biquad {n++}.mag");
        }
    }

    [Fact]
    public void ParametricEq()
    {
        foreach (var c in R["parametric"].Objects())
        {
            var fx = FxJson.FromJson(new JsonObject { ["peq"] = new JsonObject { ["on"] = true, ["bands"] = c["bands"]!.DeepClone() } });
            var cfg = fx.Parametric;
            var fs = c["fs"].D();
            // saved bands are clamped on load; the reference computes from the unclamped ones, which clamp the same way
            Same(c["k"], List(cfg.Bands, b => Arr(Parametric.Coeffs(b, fs))), "coeffs");
            Same(c["l"], Arr(Probe.Select(f => Parametric.ResponseDb(cfg, f, true, fs))), "left");
            Same(c["r"], Arr(Probe.Select(f => Parametric.ResponseDb(cfg, f, false, fs))), "right");
            Same(c["grid"], Arr(Parametric.ToGrid(cfg)), "grid");
        }
        foreach (var c in R["graphic"].Objects())
            Same(c["bands"], Arr(Parametric.FromGraphic(c["gains"].Floats()).Select(b => b.GainDb)), "graphic");
    }

    [Fact]
    public void LayersTargetsAndGrid()
    {
        foreach (var c in R["layers"].Objects())
        {
            Same(c["user"], Arr(Layers.UserCurve(c["gains"].Floats())), "user");
            Same(c["bass"], Arr(Layers.BassShelf(c["boost"].F(), c["corner"].I())), "bass");
            Same(c["tilt"], Arr(Layers.Tilt(c["bt"].F(), c["tt"].F())), "tilt");
            Same(c["warmth"], Arr(Biquad.ToGrid(Layers.Warmth(c["w"].F()))), "warmth");
        }
        Same(R["targets"], List(Enum.GetValues<TargetCurve>(), t => new JsonObject
        {
            ["name"] = J.Name(t), ["label"] = t.Label(), ["alone"] = Arr(Layers.Target(t, false)), ["autoEq"] = Arr(Layers.Target(t, true)),
        }));
        Same(R["grid"], new JsonObject
        {
            ["centers"] = Arr(Grid.Centers), ["edges"] = Arr(Grid.Edges), ["labels"] = List(Enumerable.Range(0, Grid.N), i => Grid.Label(i)),
        });
    }

    [Fact]
    public void ReverbAndVirtualizer()
    {
        foreach (var c in R["reverb"].Objects())
        {
            var k = ProfileJson.Controls(c["c"]!.AsObject());
            var amount = c["amount"].F();
            Same(c["p"], ParityProfiles.Reverb(ReverbMath.ToParams(k, amount)), "params");
            Assert.Equal(c["decay"].I(), ReverbMath.EffectiveDecayMs(k));
            Assert.Equal(c["base"].I(), ReverbMath.DecayBaseMs(k.Decay));
            Same(c["size"], Num(ReverbMath.SizeFactor(k.Size)));
            Same(c["wetDb"], Num(ReverbMath.WetDb(k.Wet)));
            Assert.Equal(c["label"].S(), ReverbMath.SizeLabel(k.Size));
            Same(c["virt"], List(Enum.GetValues<VirtMode>(), m => ParityProfiles.Virt(VirtMath.ToParams(m, k.Size, amount, cls: DeviceClass.Speaker))), "virt");
        }
    }

    [Fact]
    public void GraphicEqMaths()
    {
        foreach (var c in R["eqMath"].Objects())
        {
            float g = c["g"].F(), y = c["y"].F();
            var d = c["depth"].I();
            var combined = EqMath.Combined(c["gains"].Floats(), c["bass"].F());
            Same(c["clamp"], Num(EqMath.ClampGain(g)));
            Same(c["toY"], Num(EqMath.GainToY(g, 300f, 12f)));
            Same(c["toGain"], Num(EqMath.YToGain(y, 300f, 12f)));
            Same(c["v"], Arr(EqMath.ShapeGains(EqShape.V, d)));
            Same(c["u"], Arr(EqMath.ShapeGains(EqShape.U, d)));
            Same(c["combined"], Arr(combined));
            Same(c["preamp"], Num(EqMath.PreampDb(combined, c["lim"].B())));
            Assert.Equal(c["loudMb"].I(), EqMath.LoudnessMb(d));
            Same(c["spline"], List(EqMath.CatmullRom(c["xs"].Floats(), c["ys"].Floats()), s => Arr(new[] { s.C1x, s.C1y, s.C2x, s.C2y, s.X, s.Y })));
        }
    }

    [Fact]
    public void DynamicsAndBalance()
    {
        foreach (var c in R["dynamics"].Objects())
        {
            float dyn = c["dyn"].F(), comp = c["comp"].F();
            Same(c["plan"], ParityProfiles.Mbc(MbcMath.Build(dyn, comp, c["night"].B(), c["warm"].F())), "mbc");
            Same(c["balanceDb"], Arr(Balance.Gains(c["balance"].I())));
            Same(c["static"], Num(MbcMath.StaticGainDb(c["x"].F(), dyn, -18f, 3f, comp)));
        }
    }

    [Fact]
    public void DoseAndVolume()
    {
        var log = new DoseLog();
        foreach (var c in R["dose"].Objects())
        {
            var day = c["day"].L(); var dt = c["dt"].D(); var dba = c["dba"].F();
            log.Add(day, dt, dba);
            var s = log.Snapshot(day, 70f, 1f);
            Same(c["today"], Num(s.TodayPercent));
            Same(c["week"], Num(s.WeekPercent));
            Assert.Equal(c["min"].I(), s.TodayMinutes);
            Same(c["fraction"], Num(DoseMath.Fraction(dt, dba)));
            if (c["json"] is { } j)
            {
                Same(Json.Parse(j.S()), Json.Parse(log.ToJson()), "dose json");
                Assert.Equal(s, DoseLog.FromJson(j.S()).Snapshot(day, 70f, 1f) with { });
            }
        }
        foreach (var c in R["volume"].Objects())
        {
            var (l, s) = VolumeMath.Attenuation(c["index"].I(), c["max"].I(), c["db"].F());
            Same(c["l"], Num(l)); Same(c["s"], Num(s));
        }
    }

    [Fact]
    public void Meters()
    {
        var m = new MeterMath();
        var n = 0;
        foreach (var c in R["meters"].Objects())
        {
            float[] i = c["i"].Floats(), p = c["p"].Floats(), o = c["o"].Floats();
            if (c["reset"].B()) m.Reset();
            var s = m.Update(c["now"].L(), i, p, o, -1f, n++);
            Same(c["in"], Arr(s.Input)); Same(c["pre"], Arr(s.BeforeLimiter)); Same(c["out"], Arr(s.Output)); Same(c["hold"], Arr(s.Hold));
            Same(c["clip"], List(s.Clip, x => x)); Same(c["excess"], Num(s.ExcessDb));
            Same(c["lin"], Num(BlockMath.Linear(c["linOf"].F())));
            Same(c["ab"], Num(BlockMath.CompareGain(i[0] * i[0], i[1] * i[1], p[0])));
        }
    }

    [Fact]
    public void GraphShapesAndBars()
    {
        foreach (var c in R["graph"].Objects())
        {
            var total = c["total"].Floats();
            float hz = c["hz"].F(), x = c["x"].F(), db = c["db"].F();
            Same(c["xf"], Num(GraphMath.XFraction(hz))); Same(c["fa"], Num(GraphMath.FreqAt(x))); Same(c["yf"], Num(GraphMath.YFraction(db, 15f)));
            Same(c["dbAt"], Num(GraphMath.DbAt(x, 24f))); Same(c["range"], Num(GraphMath.Range(total))); Same(c["resp"], Num(GraphMath.ResponseAt(total, hz)));
            Assert.Equal(c["hit"].I(), GraphMath.Hit(c["xs"].Floats(), c["ys"].Floats(), c["tx"].F(), c["ty"].F(), 60f));
            Same(c["drag"], Num(GraphMath.DragGain(db, x * 10f, hz / 1000f)));
        }
        foreach (var c in R["shapes"].Objects())
        {
            Same(c["r"], Num(HeroShapes.Radius(c["s"].I(), c["q"].F(), c["t"].F(), c["e"].F())));
            int bar = c["bar"].I(), amount = c["amount"].I();
            Assert.Equal(c["at"].I(), VizMath.AmountAt(c["x"].F(), 400f));
            Assert.Equal(c["step"].I(), VizMath.Step(amount, bar - 17));
            Assert.Equal(c["band"].I(), VizMath.Band(bar, 36, 56));
            Same(c["h"], Num(VizMath.BarHeight(c["level"].F(), c["on"].B(), 120f, 3f)));
            Same(c["alpha"], Num(VizMath.BarAlpha(bar, 36, amount)));
        }
    }

    [Fact]
    public void SpectrumAndLevels()
    {
        var smooth = new SpectrumSmoother();
        foreach (var c in R["spectrum"].Objects())
        {
            var x = c["x"].Floats();
            var mags = new SpectrumFft(x.Length).Analyze(x);
            var bands = new float[SpectrumBands.Count];
            SpectrumBands.Map(mags, 48000f / x.Length, bands);
            Same(c["mags"], Arr(mags), "mags"); Same(c["bands"], Arr(bands), "bands");
            Assert.Equal(c["moving"].B(), smooth.Step(bands, c["dt"].F(), c["speed"].I()));
            Same(c["level"], Arr(smooth.Level)); Same(c["peak"], Arr(smooth.Peak));
            Assert.Equal(c["bandOf"].I(), SpectrumBands.BandOf(c["tone"].F()));
        }
        var cur = new VizFrame();
        static JsonNode D(VizFrame v) => Arr(new[] { v.Rms, v.Bass, v.Mid, v.High, v.RmsDb, v.Centroid });
        foreach (var c in R["viz"].Objects())
        {
            var m = Viz.Measure(c["wave"]!.AsArray().Select(v => (byte)v.I()).ToArray(), c["fft"]!.AsArray().Select(v => (sbyte)v.I()).ToArray(), 48000);
            cur = Viz.Smooth(cur, m);
            Same(c["m"], D(m), "measure"); Same(c["smooth"], D(cur), "smooth");
        }
    }

    [Fact]
    public void KeysRulesAndImpulses()
    {
        foreach (var c in R["keys"].Objects())
        {
            var k = Enum.Parse<PadKey>(c["key"].S());
            Assert.Equal(c["action"]?.S(), GamepadKeys.Action(k)?.ToString().ToUpperInvariant());
            Same(c["graph"], List(new[] { false, true }, e => GamepadKeys.Graph(e, k).ToString().ToUpperInvariant()));
            Same(c["parametric"], List(new[] { false, true }, e => GamepadKeys.Parametric(e, k).ToString().ToUpperInvariant()));
        }
        foreach (var c in R["tabs"].Objects()) Assert.Equal(c["r"].I(), GamepadKeys.Tab([0, 1, 2], c["c"].I(), c["d"].I()));
        foreach (var c in R["rules"].Objects())
        {
            var run = new CaptureRules.Run(c["now"].L(), c["started"].L(), c["block"].L(), c["signal"].L(), c["seen"].L(),
                c["active"]!.AsArray().Select(v => v.L()).ToList(), c["played"]?.L());
            Assert.Equal(c["verdict"].S(), CaptureRules.Check(run).ToString().ToUpperInvariant());
            Assert.Equal(c["still"].B(), CaptureRules.StillPlaying(c["closed"]?.L(), c["seenAt"].L()));
        }
        foreach (var c in R["ir"].Objects())
        {
            var x = c["x"].Floats();
            Same(c["gain"], Num(IrNorm.Normalise(x, c["ch"].I(), c["frames"].I())), "gain");
            Same(c["y"], Arr(x), "ir");
        }
    }
}
