using System.Diagnostics;

// the engine's own start, on a machine with no audio device and no driver: it has to say so, not crash
if (args is ["noaudio"]) return NoAudio.Run();
if (args is ["soak", var length, var withCompander])
    return Soak.Run(new Harness(), double.Parse(length, System.Globalization.CultureInfo.InvariantCulture), withCompander == "1");

var harness = new Harness();
var failures = 0;
void Check(bool ok, string what)
{
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")}  {what}");
}

Check(EelCatalog.All.Count(x => !x.Hidden) == 31, "31 scripts are shown");

// ---------------------------------------------------------------- each effect alone
Console.WriteLine();
Console.WriteLine($"{"effect",-44} {"on, dB",8} {"off, dB",8}  result");
var dry = new Dictionary<float, (float[] In, float[] Out)>();
(float[] In, float[] Out) Reference(float peak)
{
    if (dry.TryGetValue(peak, out var d)) return d;
    var stimulus = Harness.Stimulus(harness.Rate, 1.5, peak);
    harness.Apply(Cases.Dry, new FxEnv());
    harness.Process(stimulus);
    return dry[peak] = (stimulus, harness.Process(stimulus));
}
var only = args.Length > 0 ? args[0] : "";
foreach (var c in Cases.All(harness.Assets).Where(x => x.Name.Contains(only, StringComparison.OrdinalIgnoreCase)))
{
    var (stimulus, reference) = Reference(c.Peak);
    harness.Control.SetVolume(c.Volume, c.Volume);
    harness.Apply(c.Profile, c.Env);
    for (var t = 0.0; t < c.Warm; t += 1.5) harness.Process(stimulus);
    var wet = harness.Process(stimulus);
    harness.Control.CheckOutput();
    var refused = harness.Status.Flow.Values.OfType<FxState.Failed>().Select(x => x.Error)
        .Concat(harness.Status.Scripts.Values.OfType<FxState.Failed>().Select(x => x.Error))
        .Concat(harness.Control.SessionNote is { } n ? [n] : []).ToList();

    harness.Apply(Cases.Dry, new FxEnv());
    for (var i = 0; i < 4; i++) harness.Process(stimulus);
    var back = harness.Process(stimulus);

    var changed = Harness.Difference(reference, wet);
    var returned = Harness.Difference(reference, back);
    var finite = wet.All(float.IsFinite) && wet.All(x => Math.Abs(x) <= 1f);
    var ok = finite && refused.Count == 0 && returned < -60 && (c.ChangesNothing ? changed < -60 : changed > -40);
    if (!ok) failures++;
    Console.WriteLine($"{c.Name,-44} {changed,8:0.0} {returned,8:0.0}  {(ok ? c.ChangesNothing ? "ok (flat is dry)" : "ok" : "FAIL")}" +
        $"{(finite ? "" : " not finite or over full scale")}{string.Concat(refused.Select(x => " " + x))}");
}
harness.Control.SetVolume(0, 0);

if (only.Length == 0)
{
    // ---------------------------------------------------------------- the curve beside AutoEQ and parametric bands
    Console.WriteLine();
    double Level(Profile p, double hz)
    {
        var tone = new float[harness.Rate / 512 * 512 * 2];
        for (var i = 0; i < tone.Length / 2; i++) tone[2 * i] = tone[2 * i + 1] = (float)(.05 * Math.Sin(2 * Math.PI * hz * i / harness.Rate));
        harness.Apply(p, new FxEnv(AutoEq: Cases.Headphones));
        harness.Process(tone);
        var wet = harness.Process(tone);
        double sum = 0;
        for (var i = wet.Length / 2; i < wet.Length; i++) sum += (double)wet[i] * wet[i];
        return 10 * Math.Log10(sum / (wet.Length - wet.Length / 2) + 1e-20);
    }
    Profile Deep(int depth) => Cases.Dry with
    {
        Tone = Cases.Dry.Tone with { Shape = EqShape.V, Base = EqShape.V, Depth = depth, Gains = EqMath.ShapeGains(EqShape.V, depth) },
        Switches = Cases.Dry.Switches with { Tone = true, Eq = true, Autoeq = true },
        Fx = new EffectsConfig { Parametric = new ParametricConfig(true, new[] { new PeqBand(PeqType.Peak, 3000, 4, 1) }.ToEqList()) },
    };
    // 63 Hz against 1 kHz, so that the preamp's own share drops out
    var measured = Level(Deep(90), 63) - Level(Deep(30), 63) - (Level(Deep(90), 1000) - Level(Deep(30), 1000));
    var deep = Layers.UserCurve(EqMath.ShapeGains(EqShape.V, 90));
    var shallow = Layers.UserCurve(EqMath.ShapeGains(EqShape.V, 30));
    var expected = deep[5] - shallow[5] - (deep[17] - shallow[17]);
    Check(Math.Abs(measured - expected) < 1, $"AutoEQ + parametric + V: depth 90 against 30 moves 63 Hz by {measured:0.00} dB over 1 kHz, the curve says {expected:0.00}");
    harness.Apply(Cases.Dry, new FxEnv());

    // ---------------------------------------------------------------- everything at once
    Console.WriteLine();
    Console.WriteLine($"{"everything on",-30} {"delay ms",9} {"CPU % of a core",16}  result");
    var without = new Dictionary<int, double>();
    foreach (var compander in new[] { false, true })
        foreach (var rate in new[] { 44100, 48000, 96000, 192000 })
        {
            harness.SwitchRate(rate);
            var (profile, env) = Cases.Everything(harness.Assets, compander);
            harness.Control.SetVolume(20, 20);
            harness.Apply(profile, env);
            var stimulus = Harness.Stimulus(rate, 2, .9f);
            harness.Process(stimulus);
            var long_ = Harness.Stimulus(rate, 10, .9f);
            var clock = Stopwatch.StartNew();
            var wet = harness.Process(long_);
            var cpu = clock.Elapsed.TotalSeconds / (long_.Length / 2.0 / rate) * 100;
            var finite = wet.All(float.IsFinite) && wet.All(x => Math.Abs(x) <= 1f);

            // the first sound of an impulse after silence (later reflections can be louder)
            harness.Process(new float[rate / 512 * 512 * 2 * 3]);
            var impulse = new float[rate / 512 * 512 * 2];
            const int at = 4096;
            impulse[at * 2] = impulse[at * 2 + 1] = .5f;
            var echo = harness.Process(impulse);
            var peak = echo.Max(Math.Abs);
            var onset = 0;
            while (onset < echo.Length / 2 && Math.Abs(echo[onset * 2]) < peak * .1f) onset++;
            var delay = (onset - at) * 1000.0 / rate;

            var failed = harness.Status.Flow.Values.OfType<FxState.Failed>().Select(x => x.Error)
                .Concat(harness.Status.Scripts.Values.OfType<FxState.Failed>().Select(x => x.Error)).ToList();
            // the compander's analysis window adds about 40 ms in the sound engine, as on Android: held where it is
            var known = rate switch { 44100 => 62.0, 48000 => 57.7, 96000 => 60.4, _ => 61.8 };
            var inTime = compander ? Math.Abs(delay - known) <= 3 : delay >= 0 && delay < 40;
            // what the interface shows for the compander is what it adds to an impulse here
            var info = harness.Chain.Read();
            var shown = info.CompanderFrames * 1000.0 / rate;
            if (compander) inTime &= Math.Abs(delay - without[rate] - shown) <= 3;
            else without[rate] = delay;
            var ok = finite && inTime && failed.Count == 0 && harness.Control.Failed == null && cpu < 100;
            if (!ok) failures++;
            Console.WriteLine($"{$"{rate / 1000.0} kHz{(compander ? " + compander" : "")}",-30} {delay,9:0.0} {cpu,16:0.0}  {(ok ? compander ? "ok, over 40 ms: known, the compander itself" : "ok" : "FAIL")}" +
                $"{(finite ? "" : " not finite or over full scale")}{string.Concat(failed.Select(x => " " + x))} " +
                $"(chain delay {info.DelayFrames * 1000.0 / rate:0.0} ms, compander reported {info.CompanderFrames * 1000.0 / rate:0.0} ms)");
        }
    harness.SwitchRate(48000);
    harness.Apply(Cases.Dry, new FxEnv());

    Console.WriteLine();
    failures += await SessionChecks.Run(harness);
}

Console.WriteLine();
Console.WriteLine(failures == 0 ? "PASS" : $"FAIL: {failures}");
return failures == 0 ? 0 : 1;
