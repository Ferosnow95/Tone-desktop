/// <summary>One effect: the settings that switch it on, and what it needs around it.</summary>
internal sealed record Case(string Name, Profile Profile, FxEnv Env)
{
    public float Peak { get; init; } = .5f;
    /// <summary>Positive dB below full volume, for the effects that follow the volume.</summary>
    public double Volume { get; init; }
    /// <summary>How long it runs before it is measured.</summary>
    public double Warm { get; init; } = 1.5;
    public bool ChangesNothing { get; init; }
}

internal static class Cases
{
    private static readonly ToneConfig Flat = new()
    {
        Shape = EqShape.Flat, Base = EqShape.Flat, Gains = EqMath.ShapeGains(EqShape.Flat, 0), Bass = 0, Loudness = 0, Limiter = false,
    };
    private static readonly Switches Nothing = new(false, false, false, false, false, false, false, false, false, false, false, false);

    /// <summary>Every switch off: the chain passes the audio as it came.</summary>
    public static readonly Profile Dry = new() { Tone = Flat, Switches = Nothing };

    private static Profile Tone(Func<ToneConfig, ToneConfig>? tone = null, Func<Switches, Switches>? switches = null,
        Func<EffectsConfig, EffectsConfig>? fx = null) => Dry with
    {
        Tone = tone?.Invoke(Flat) ?? Flat,
        Switches = (switches ?? (x => x))(Nothing with { Tone = true }),
        Fx = fx?.Invoke(new EffectsConfig()) ?? new EffectsConfig(),
    };

    private static Profile Space(Func<Switches, Switches> switches, Func<SpaceConfig, SpaceConfig>? space = null,
        CaptureFx? capture = null, Func<EffectsConfig, EffectsConfig>? fx = null) => Dry with
    {
        Space = space?.Invoke(new SpaceConfig()) ?? new SpaceConfig(),
        Switches = switches(Nothing with { Space = true }),
        Capture = capture ?? new CaptureFx(),
        Fx = fx?.Invoke(new EffectsConfig()) ?? new EffectsConfig(),
    };

    private static Profile Script(params string[] ids) => Dry with
    {
        Fx = new EffectsConfig { LiveProg = ids.Aggregate(new LiveProgConfig(), (l, id) => l.Add(id)) },
    };

    /// <summary>Scripts that do nothing until a setting is moved, and the setting moved here.</summary>
    public static readonly Dictionary<string, (string Key, float Value)[]> Settings = new()
    {
        ["builtin:deesser.eel"] = [("amount", 100), ("sensitivity", 100), ("frequency", 5000)],
        // it delays both channels alike, so the dry signal is mixed in to hear the delay
        ["builtin:timeAdjustment.eel"] = [("slider1", 10), ("slider3", 0)],
        ["builtin:stereoPhaseInvert.eel"] = [("mode", 1)],
        ["builtin:stereoFieldManipulator.eel"] = [("slider2", 160)],
    };

    private static Profile WithSettings(Profile p, string id) => !Settings.TryGetValue(id, out var set) ? p : p with
    {
        Fx = p.Fx with
        {
            LiveProg = p.Fx.LiveProg with
            {
                Values = p.Fx.LiveProg.Values.With(id, new EqMap<string, float>(set.Select(x => new KeyValuePair<string, float>(x.Key, x.Value)))),
            },
        },
    };

    public static readonly AutoEqProfile Headphones = new("Test", "test", "test", -3f,
        new ParamFilter[] { new(FilterType.Lsc, 105, 5f, .7f), new(FilterType.Pk, 2500, -6f, 1.4f), new(FilterType.Hsc, 8000, 3f, .7f) }.ToEqList());

    public static DdcData Ddc(string assets) => DdcParser.Parse("mh750", File.ReadAllText(Path.Combine(assets, "DDC", "mh750.vdc")))!;

    public static readonly HearingResult Hearing = new(new[] { 0f, 2f, 5f, 8f, 10f }.ToEqList(), new[] { 0f, 1f, 3f, 6f, 9f }.ToEqList(), "Test");

    private static PeqBand Band => new(PeqType.Peak, 800, 8, 1);

    public static List<Case> All(string assets)
    {
        var none = new FxEnv();
        List<Case> all =
        [
            new("EQ V shape", Tone(t => t with { Shape = EqShape.V, Gains = EqMath.ShapeGains(EqShape.V, 60) }, s => s with { Eq = true }), none),
            new("EQ U shape", Tone(t => t with { Shape = EqShape.U, Gains = EqMath.ShapeGains(EqShape.U, 60) }, s => s with { Eq = true }), none),
            new("EQ custom", Tone(t => t with { Shape = EqShape.Custom, Gains = new[] { 0f, 0, 6, 0, -6, 0, 6, 0, 0, 0 }.ToEqList() }, s => s with { Eq = true }), none),
            new("EQ flat", Tone(switches: s => s with { Eq = true }), none) { ChangesNothing = true },
            new("Parametric EQ", Tone(switches: s => s with { Eq = true }, fx: f => f with { Parametric = new ParametricConfig(true, new[] { Band }.ToEqList()) }), none),
            new("Bass boost", Tone(t => t with { Bass = 100 }, s => s with { Bass = true }), none),
            new("Loudness", Tone(t => t with { Loudness = 100 }, s => s with { Loudness = true }), none),
            new("Balance", Tone(t => t with { Balance = 80 }), none),
            new("AutoEQ", Tone(switches: s => s with { Autoeq = true }), new FxEnv(AutoEq: Headphones)),
            new("DDC", Tone(switches: s => s with { Ddc = true }), new FxEnv(Ddc: Ddc(assets))),
            new("Target curve", Tone(t => t with { Target = TargetCurve.Harman }), none),
            new("Tilt", Tone(t => t with { BassTilt = 4, TrebleTilt = -3 }), none),
            new("Virtual bass", Tone(fx: f => f with { VirtualBass = new VirtualBassConfig(true, 100, 85) }), none),
            new("Volume-aware loudness", Tone(fx: f => f with { Loudness = new DynLoudnessConfig(true, 80, 100) }), none) { Volume = 30, Warm = 3 },
            new("Hearing match", Tone(fx: f => f with { Hearing = new HearingConfig(true, 100) }), new FxEnv(Hearing: Hearing)),
            new("Reverb (adjustable)", Space(s => s with { Reverb = true }), none),
        ];
        foreach (var (id, name) in EffectsConfig.EngineReverbs)
            all.Add(new($"Studio reverb: {name}", Space(s => s with { Reverb = true }, fx: f => f with { Reverb = new ReverbEngineConfig(id, true) }), none));
        all.Add(new("Virtualizer", Space(s => s with { Virtualizer = true }, x => x with { VirtMode = VirtMode.Headphones }), none));
        all.Add(new("Depth surround", Dry with { Fx = new EffectsConfig { LiveProg = new LiveProgConfig().Depth(true) } }, none));
        for (var i = 0; i < CaptureFx.CrossfeedModes.Length; i++)
            all.Add(new($"Crossfeed: {CaptureFx.CrossfeedModes[i]}", Space(s => s with { Crossfeed = true }, capture: new CaptureFx(CrossfeedMode: i)), none));
        all.Add(new("Stereo widening", Space(s => s with { Widen = true }, capture: new CaptureFx(Widen: 90)), none));
        var impulse = new CaptureFx(ConvolverFile: "builtin:CorredHRTF_Surround1.wav");
        foreach (var mode in Enum.GetValues<IrMode>())
            all.Add(new($"Convolver: {mode.Label()}", Space(s => s with { Convolver = true }, capture: impulse, fx: f => f with { Convolver = new ConvolverOptions(mode) }), none));
        all.Add(new("Convolver: level normalised", Space(s => s with { Convolver = true }, capture: impulse,
            fx: f => f with { Convolver = new ConvolverOptions(IrMode.Original, true) }), none));
        all.AddRange(
        [
            new("Preamp", Dry with { Capture = new CaptureFx(TrimDb: -6, TrimOn: true) }, none),
            new("Compressor", Tone(t => t with { Dynamics = 100 }, s => s with { Comp = true }), none),
            new("Night mode", Tone(t => t with { Night = true }, s => s with { Comp = true }), none),
            new("Compander", Tone(fx: f => f with
            {
                Compander = new CompanderConfig { On = true, Gains = new[] { .5f, .4f, .3f, 0f, -.3f, -.4f, -.5f }.ToEqList() },
            }), none),
            new("Vacuum tube", Tone(fx: f => f with { Tube = new TubeConfig(true, 9) }), none),
            new("Limiter", Tone(t => t with { Limiter = true }), none) { Peak = .99f },
            new("Dynamic bass", Tone(t => t with { DynBass = 100 }, s => s with { DynBass = true }), none),
            new("Analog warmth", Tone(t => t with { Warmth = 100 }, s => s with { Warmth = true }), none),
            new("Ear safety auto guard", Dry with
            {
                Fx = new EffectsConfig { EarSafety = new EarSafetyConfig(true, SafetyMode.AutoGuard, true, EarSafetyConfig.CeilMin, EarSafetyConfig.SplMax) },
            }, none) { Peak = .99f, Warm = 8 },
        ]);
        foreach (var s in EelCatalog.All.Where(x => !x.Hidden))
        {
            var id = "builtin:" + s.File;
            var profile = id == LiveProgConfig.DepthId
                // depth surround has its own switch and slot
                ? Dry with { Fx = new EffectsConfig { LiveProg = new LiveProgConfig().Depth(true) } }
                : WithSettings(Script(id), id);
            all.Add(new($"Script: {s.Name}{(Settings.ContainsKey(id) ? " (setting moved)" : "")}", profile, none));
        }
        all.Add(new("Three scripts stacked", Script("builtin:tape.eel", "builtin:air.eel", "builtin:vinyl.eel"), none));
        return all;
    }

    /// <summary>Everything that can run together; the compander is asked for separately.</summary>
    public static (Profile Profile, FxEnv Env) Everything(string assets, bool compander)
    {
        var profile = new Profile
        {
            Space = new SpaceConfig() with { VirtMode = VirtMode.Headphones },
            Tone = new ToneConfig
            {
                Shape = EqShape.V, Gains = EqMath.ShapeGains(EqShape.V, 60), Bass = 40, Loudness = 30, Limiter = true, Target = TargetCurve.Harman,
                BassTilt = 1, TrebleTilt = 1, Balance = 10, Dynamics = 50, Night = true, Warmth = 40, DynBass = 40,
            },
            Switches = new Switches(Crossfeed: true, Widen: true, Convolver: true),
            Capture = new CaptureFx(Widen: 60, ConvolverFile: "builtin:CorredHRTF_Surround1.wav", TrimDb: -3, TrimOn: true),
            Fx = new EffectsConfig
            {
                Parametric = new ParametricConfig(true, new[] { Band }.ToEqList()),
                Compander = new CompanderConfig { On = compander },
                Tube = new TubeConfig(true, 3),
                VirtualBass = new VirtualBassConfig(true, 50, 85),
                Loudness = new DynLoudnessConfig(true, 80, 75),
                Hearing = new HearingConfig(true, 50),
                EarSafety = new EarSafetyConfig(true, SafetyMode.AutoGuard),
                LiveProg = new[] { "builtin:tape.eel", "builtin:air.eel", "builtin:vinyl.eel" }.Aggregate(new LiveProgConfig().Depth(true), (l, id) => l.Add(id)),
            },
        };
        return (profile, new FxEnv(Headphones, Ddc(assets), Hearing));
    }
}
