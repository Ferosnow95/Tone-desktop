/// <summary>The app's own path: storage, the control thread, meters, spectrum, the clamp and the self check.</summary>
internal static class SessionChecks
{
    public static async Task<int> Run(Harness h)
    {
        var failures = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failures++;
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")}  {what}");
        }

        // a session effect pushing past full scale is clamped and counted
        h.Apply(Cases.Dry, new FxEnv());
        var loud = Harness.Stimulus(h.Rate, 1.5, .9f);
        Harness.tone_get_meters(out _);
        var boost = SessionDynamics.From(EffectPlan.Build(new Profile()))! with
        {
            InputGainsDb = new[] { 12f, 12f }.ToEqList(), Limiter = false, PreEqOn = false, PostEqOn = false, Mbc = MbcPlan.Off,
        };
        Check(h.Chain.SetSessionDynamics(boost), "the session takes dynamics");
        h.Process(loud);
        var hot = h.Process(loud);
        Harness.tone_get_meters(out var meters);
        h.Chain.SetSessionDynamics(null);
        Check(hot.Max(Math.Abs) == 1f && meters.Clipped > 0, $"over full scale after the engine is clamped and counted ({meters.Clipped} frames)");

        var data = Path.Combine(h.Folder, "data");
        var user = Path.Combine(h.Folder, "user");
        var store = new ProfileStore(data, user);
        var repo = new FxRepo(data, h.Assets, h.Status, userFolder: user);
        var route = new RouteInfo(DeviceClass.Headphones, "Wired", "Test phones", "{0.0.0.00000000}.{test}");
        var global = Path.Combine(data, "profiles", "Global.json");
        Directory.CreateDirectory(Path.GetDirectoryName(global)!);
        File.WriteAllText(global, "{ half a file");

        using var session = new ToneSession(h.Chain, store, repo, h.Impulses, h.Assets, _ => (50, 100, -10f), h.Status) { SpectrumWanted = true };
        using var stop = new CancellationTokenSource();
        var audio = Harness.Stimulus(h.Rate, .25, .5f);
        var player = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested) { h.Process(audio); await Task.Delay(20); }
        });
        session.SetOutput(route);
        await Task.Delay(1500);
        Check(File.Exists(global + ".bad") && !File.Exists(global), "a broken settings file is set aside");
        var state = session.State!;
        Check(state is { Chain.Ready: true } && state.Meters.Output[0] > -60 && state.Spectrum.Max() > .1f, "meters and spectrum run");
        Check(state.Stages.Any(x => x.On), "the pipeline shows what runs");

        var profile = state.Profile with { Fx = state.Profile.Fx with { EarSafety = new EarSafetyConfig(true, SafetyMode.Monitor) } };
        session.SetProfile(profile);
        await Task.Delay(3000);
        Check(Store.ReadJson(global) != null, "an edit of a linked output is saved to Global");
        Check(store.Load(route.Key, DeviceClass.Headphones).Fx.EarSafety.On, "and loads again");
        Check(session.State!.SafetyDba > 0 && repo.Dose.EstimatedDba > 0, $"ear safety level is read and logged ({session.State.SafetyDba:0} dBA)");

        store.SetLinked(route.Key, false, DeviceClass.Headphones);
        session.SetProfile(profile with { Tone = profile.Tone with { Balance = 30 } });
        await Task.Delay(1500);
        Check(store.Load(route.Key, DeviceClass.Headphones).Tone.Balance == 30 && store.Load("other", DeviceClass.Headphones).Tone.Balance == 0,
            "an output with its own settings keeps them to itself");

        var results = await session.SelfCheck(settleMs: 400, measureMs: 600);
        foreach (var r in results)
            Console.WriteLine($"      self check {r.Effect,-12} {r.DeltaDb,6:+0.0;-0.0} dB {r.DeltaHz,7:+0;-0} Hz");
        Check(results.Count == 4 && results.All(r => r.Samples > 0) && Math.Abs(results.First(r => r.Effect == "Equalizer").DeltaDb ?? 0) > .5,
            "the self check measures each effect");

        stop.Cancel();
        await player;
        Check(h.Control.Failed == null && !h.Chain.Read().Invalid, "nothing invalid");
        return failures;
    }
}
