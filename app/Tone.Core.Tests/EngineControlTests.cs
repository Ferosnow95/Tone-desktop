namespace Tone.Core.Tests;

/// <summary>A chain that records every call.</summary>
internal sealed class FakeChain : INativeChain
{
    public readonly List<(string Name, object?[] Args)> Calls = [];
    public int Generation = 1, Rate = 48000;
    public bool Ready = true, Invalid;
    public readonly HashSet<string> Refuse = [];
    public readonly Dictionary<string, ScriptResult> ScriptResults = [];
    public readonly HashSet<int> InvalidSlots = [];

    public List<string> Names => Calls.Select(c => c.Name).ToList();
    public object?[] Last(string name) => Calls.Last(c => c.Name == name).Args;
    public int Count(string name) => Calls.Count(c => c.Name == name);
    public List<object?[]> Take(string name) => Calls.Where(c => c.Name == name).Select(c => c.Args).ToList();
    /// <summary>Whether every call of this name happened between a gate going on and off.</summary>
    public bool Gated(string name)
    {
        var on = false;
        var seen = 0;
        foreach (var (n, a) in Calls)
        {
            if (n == "Gate") on = (bool)a[0]!;
            else if (n == name) { seen++; if (!on) return false; }
        }
        return seen > 0;
    }

    private bool Log(string name, params object?[] args) { Calls.Add((name, args)); return !Refuse.Contains(name); }

    public ChainStatus Status() => new(Generation, Rate, Ready, Invalid);
    public void SetGain(float leftDb, float rightDb) => Log("SetGain", leftDb, rightDb);
    public void SetFilters(IReadOnlyList<IReadOnlyList<double>> left, IReadOnlyList<IReadOnlyList<double>> right) => Log("SetFilters", left, right);
    public bool Gate(bool on, int timeoutMs) => Log("Gate", on, timeoutMs);
    public void Compare(bool on) => Log("Compare", on);
    public float LimiterGainReductionDb() => 0f;
    public bool SetSessionReverb(ReverbParams? reverb) => Log("SessionReverb", reverb);
    public bool SetSessionVirtualizer(int strength) => Log("SessionVirtualizer", strength);
    public bool SetSessionDynamics(SessionDynamics? dynamics) => Log("SessionDynamics", dynamics);
    public bool SetLimiter(float thresholdDb, float releaseMs) => Log("SetLimiter", thresholdDb, releaseMs);
    public bool SetLimiterTruePeak(bool enable) => Log("SetLimiterTruePeak", enable);
    public bool SetPostGain(float gainDb) => Log("SetPostGain", gainDb);
    public bool SetGraphicEq(bool enable, string graphicEq) => Log("SetGraphicEq", enable, graphicEq);
    public bool SetConvolver(bool enable, float[] impulseResponse, int channels, int frames) => Log("SetConvolver", enable, channels, frames);
    public bool LoadHrtfBlobs(byte[] shortFlac, byte[] longFlac) => Log("LoadHrtfBlobs", shortFlac.Length, longFlac.Length);
    public bool SetCrossfeed(bool enable, int mode, int customFcut, int customFeed) => Log("SetCrossfeed", enable, mode);
    public bool SetReverb(bool enable, int preset) => Log("SetReverb", enable, preset);
    public bool SetStereoEnhancement(bool enable, float level) => Log("SetStereoEnhancement", enable, level);
    public bool SetVdc(bool enable, string vdcContents) => Log("SetVdc", enable, vdcContents);
    public bool SetCompander(bool enable, float timeConstant, int granularity, int tfResolution, double[] bands) => Log("SetCompander", enable, timeConstant, granularity, tfResolution, bands);
    public bool SetVacuumTube(bool enable, float levelDb) => Log("SetVacuumTube", enable, levelDb);
    public bool SetVirtualBass(bool enable, float strength, float cutoffHz) => Log("SetVirtualBass", enable, strength, cutoffHz);
    public bool SetDynamicLoudness(bool enable, double referenceSpl, double strength) => Log("SetDynamicLoudness", enable, referenceSpl, strength);
    public void SetDynamicLoudnessVolumeAttenuation(double attenuationDb) => Log("LoudnessVolume", attenuationDb);
    public bool SetEarSafety(bool enable, bool autoGuard, bool spikeGuard, double maxSplDb, double ceilingDba) => Log("SetEarSafety", enable, autoGuard, spikeGuard, maxSplDb, ceilingDba);
    public void SetEarSafetyVolume(double volumeDb) => Log("SafetyVolume", volumeDb);
    public void SetEarSafetySpeakerPaused(bool paused) => Log("SpeakerPaused", paused);
    public float EarSafetyEstimatedDba() => 70f;
    public float EarSafetyReductionDb() => 2f;
    public ScriptResult SetLiveprog(int slot, bool enable, string id, string script)
    {
        Log("SetLiveprog", slot, enable, id, script);
        return enable && ScriptResults.TryGetValue(id, out var r) ? r : new ScriptResult(true, 1);
    }
    public bool TakeLiveprogInvalid(int slot) => InvalidSlots.Remove(slot);
    public ImpulseResponse? ReadImpulseResponse(string path, int targetRate, int mode, int[] parameters)
    {
        Log("ReadImpulseResponse", Path.GetFileName(path), targetRate, mode);
        return new ImpulseResponse([2f, 2f, 0.5f, 0.5f], 2, 2);
    }
}

public class EngineControlTests
{
    private const string A = "builtin:tape.eel", B = "builtin:air.eel", C = "builtin:vinyl.eel";

    private readonly FakeChain _chain = new();
    private readonly FxStatusStore _status = new();
    private readonly EngineControl _engine;

    public EngineControlTests() =>
        _engine = new EngineControl(_chain, new Convolvers(Path.Combine(AppContext.BaseDirectory, "no-user-files"), Ref.Assets), Ref.Assets, _status);

    private static string Script(string id) => File.ReadAllText(Path.Combine(Ref.Assets, "Liveprog", id["builtin:".Length..]));
    private static FxEnv Scripts(params string[] ids) => new() { Scripts = ids.ToDictionary(x => x, Script) };
    private static Profile Stack(params string[] ids) =>
        new() { Fx = new EffectsConfig { LiveProg = ids.Aggregate(new LiveProgConfig(), (l, id) => l.Add(id)) } };

    [Fact]
    public void TheSameSettingsAreNotSentTwice()
    {
        _engine.Apply(new Profile(), new FxEnv());
        _chain.Calls.Clear();
        _engine.Apply(new Profile(), new FxEnv());
        Assert.Equal(["SetGain"], _chain.Names);
    }

    [Fact]
    public void OnlyTheChangeIsSent()
    {
        var p = new Profile();
        _engine.Apply(p, new FxEnv());
        _chain.Calls.Clear();
        _engine.Apply(p with { Tone = p.Tone with { Bass = 90 } }, new FxEnv());
        Assert.Equal(["SetGain", "SetGraphicEq"], _chain.Names);
    }

    [Fact]
    public void AnEffectSwitchingOnIsGatedAndItsAmountIsNot()
    {
        var p = new Profile();
        _engine.Apply(p, new FxEnv());
        _chain.Calls.Clear();
        _engine.Apply(p with { Fx = new EffectsConfig { Tube = new TubeConfig(true, 4f) } }, new FxEnv());
        Assert.True(_chain.Gated("SetVacuumTube"));
        Assert.Equal(1, _chain.Count("SetVacuumTube"));
        Assert.Equal(0, _chain.Count("SetCompander"));
        _chain.Calls.Clear();
        _engine.Apply(p with { Fx = new EffectsConfig { Tube = new TubeConfig(true, 8f) } }, new FxEnv());
        Assert.Equal(8f, _chain.Last("SetVacuumTube")[1]);
        Assert.Equal(0, _chain.Count("Gate"));
    }

    [Fact]
    public void CrossfeedReverbAndConvolverAreGatedAndTheirFilesLoaded()
    {
        var p = new Profile { Switches = new Switches(Reverb: false) };
        _engine.Apply(p, new FxEnv());
        _chain.Calls.Clear();
        var q = p with
        {
            Switches = p.Switches with { Crossfeed = true, Convolver = true },
            Capture = new CaptureFx(CrossfeedMode: 3, ConvolverFile: "builtin:Church.flac"),
            Fx = new EffectsConfig { Reverb = new ReverbEngineConfig(5, true) }, 
        };
        q = q with { Switches = q.Switches with { Reverb = true } };
        _engine.Apply(q, new FxEnv());
        foreach (var n in new[] { "LoadHrtfBlobs", "SetCrossfeed", "SetReverb", "ReadImpulseResponse", "SetConvolver" }) Assert.True(_chain.Gated(n), n);
        Assert.True((int)_chain.Last("LoadHrtfBlobs")[0]! > 0);
        Assert.Equal(["Church.flac", 48000, 0], _chain.Last("ReadImpulseResponse"));
        Assert.Equal([true, 2, 2], _chain.Last("SetConvolver"));
        Assert.Equal([true, 5], _chain.Last("SetReverb"));
        Assert.Null(_engine.ConvolverError);
        Assert.Equal(FxState.Ok, _status.Flow[FxId.Convolver]);

        _chain.Calls.Clear();
        _engine.Apply(q with { Capture = q.Capture with { CrossfeedMode = 4 } }, new FxEnv());
        Assert.Equal(0, _chain.Count("LoadHrtfBlobs"));
        Assert.Equal(0, _chain.Count("SetConvolver"));
        Assert.Equal([true, 4], _chain.Last("SetCrossfeed"));
    }

    [Fact]
    public void AMissingImpulseResponseSwitchesTheConvolverOff()
    {
        var p = new Profile { Switches = new Switches(Convolver: true), Capture = new CaptureFx(ConvolverFile: "user:gone.wav") };
        _engine.Apply(p, new FxEnv());
        Assert.Equal([false, 0, 0], _chain.Last("SetConvolver"));
        Assert.NotNull(_engine.ConvolverError);
        Assert.IsType<FxState.Failed>(_status.Flow[FxId.Convolver]);
    }

    [Fact]
    public void AFailedScriptIsBlockedByNameAndTheOthersKeepRunning()
    {
        _chain.ScriptResults[B] = new ScriptResult(true, -1, "line 3: oops");
        var env = Scripts(A, B, C);
        _engine.Apply(Stack(A, B, C), env);
        var sent = _chain.Take("SetLiveprog").Select(a => ((int)a[0]!, (bool)a[1]!)).ToList();
        Assert.Equal([(1, true), (2, true), (2, false), (3, true)], sent);
        Assert.Equal(FxState.Ok, _status.Scripts[A]);
        Assert.Equal(FxState.Ok, _status.Scripts[C]);
        Assert.Equal(new FxState.Failed("line 3: oops"), _status.Scripts[B]);
        Assert.Equal("line 3: oops", _status.BlockedScript(B, Script(B).GetHashCode()) ?? _status.BlockedScript(B, _engine.Applied!.Fx.Scripts[2].Text.GetHashCode()));

        _chain.Calls.Clear();
        _engine.Apply(Stack(A, B, C), env);
        // the blocked one leaves the plan; its slot is cleared and nothing else is touched
        Assert.Equal([2], _chain.Take("SetLiveprog").Select(a => (int)a[0]!));
        Assert.False((bool)_chain.Last("SetLiveprog")[1]!);
        Assert.Equal([1, 3], _engine.Applied!.Fx.Scripts.Keys.Order());
        Assert.Equal(new FxState.Failed("line 3: oops"), _status.Scripts[B]);
    }

    [Theory]
    [InlineData(0, "the script has no @init section")]
    [InlineData(-2, "the script has no @sample section")]
    [InlineData(-1, "syntax error")]
    [InlineData(-9, "the script could not be loaded (code -9)")]
    public void ScriptCodesHaveWords(int code, string words)
    {
        _chain.ScriptResults[A] = new ScriptResult(true, code);
        _engine.Apply(Stack(A), Scripts(A));
        Assert.Equal(new FxState.Failed(words), _status.Scripts[A]);
    }

    [Fact]
    public void AScriptGivingInvalidAudioIsReportedAlone()
    {
        _engine.Apply(Stack(A, B), Scripts(A, B));
        _chain.InvalidSlots.Add(2);
        _engine.Poll();
        Assert.Equal(FxState.Ok, _status.Scripts[A]);
        Assert.IsType<FxState.Failed>(_status.Scripts[B]);
        Assert.Null(_engine.Failed);
    }

    [Fact]
    public void InvalidOutputFailsTheEngineOnce()
    {
        _engine.Apply(new Profile(), new FxEnv());
        _chain.Invalid = true;
        _engine.Poll();
        _engine.Poll();
        Assert.NotNull(_engine.Failed);
        Assert.IsType<FxState.Failed>(_status.Flow[FxId.Engine]);
    }

    [Fact]
    public void ARefusedSettingIsReported()
    {
        _chain.Refuse.Add("SetVirtualBass");
        _engine.Apply(new Profile { Fx = new EffectsConfig { VirtualBass = new VirtualBassConfig(true) } }, new FxEnv());
        Assert.IsType<FxState.Failed>(_status.Flow[FxId.VirtualBass]);
    }

    [Fact]
    public void ARebuiltEngineGetsEverythingAgainAtTheNewRate()
    {
        var p = new Profile
        {
            Switches = new Switches(Convolver: true, Crossfeed: true),
            Capture = new CaptureFx(CrossfeedMode: 3, ConvolverFile: "builtin:Church.flac"),
            Fx = new EffectsConfig { Parametric = new ParametricConfig(true, [new PeqBand(GainDb: 6f)]), Tube = new TubeConfig(true) },
        };
        _engine.SetVolume(12, 20);
        _engine.Apply(p, new FxEnv());
        var first = (IReadOnlyList<IReadOnlyList<double>>)_chain.Last("SetFilters")[0]!;
        var sent = _chain.Names.Order().ToList();

        _chain.Calls.Clear();
        _chain.Generation = 2;
        _chain.Rate = 96000;
        _engine.Poll();
        Assert.Equal(sent, _chain.Names.Order().ToList());
        var second = (IReadOnlyList<IReadOnlyList<double>>)_chain.Last("SetFilters")[0]!;
        Assert.NotEqual(first[0][0], second[0][0]);
        Assert.Equal(96000, _chain.Last("ReadImpulseResponse")[1]);
        Assert.Equal([-20.0], _chain.Last("SafetyVolume"));

        _chain.Calls.Clear();
        _engine.Poll();
        Assert.Empty(_chain.Calls);
    }

    [Fact]
    public void NothingButTheGainIsSentUntilTheEngineIsReady()
    {
        _chain.Ready = false;
        _engine.Apply(new Profile(), new FxEnv());
        _engine.SetVolume(3, 3);
        Assert.Equal(["SetGain"], _chain.Names);
        _chain.Ready = true;
        _engine.Poll();
        Assert.Equal(1, _chain.Count("SetGraphicEq"));
        Assert.Equal(1, _chain.Count("LoudnessVolume"));
    }

    [Fact]
    public void VolumeIsSentWhenItChanges()
    {
        _engine.Apply(new Profile(), new FxEnv());
        _engine.SetVolume(10, 15);
        _engine.SetVolume(10, 15);
        _engine.SetVolume(11, 16);
        Assert.Equal([10.0, 11.0], _chain.Take("LoudnessVolume").Select(a => (double)a[0]!));
        Assert.Equal([-15.0, -16.0], _chain.Take("SafetyVolume").Select(a => (double)a[0]!));
    }

    [Fact]
    public void SafetyLevelIsReadOnlyWhileEarSafetyRuns()
    {
        _engine.Apply(new Profile(), new FxEnv());
        Assert.Equal((0f, 0f), _engine.SafetyLevel());
        _engine.Apply(new Profile { Fx = new EffectsConfig { EarSafety = new EarSafetyConfig(true) } }, new FxEnv());
        Assert.Equal((70f, 2f), _engine.SafetyLevel());
    }

    [Fact]
    public void SessionEffectsFollowTheProfileAndOnlyChangesAreSent()
    {
        var p = new Profile();
        _engine.Apply(p, new FxEnv());
        Assert.NotNull(_chain.Last("SessionReverb")[0]);
        Assert.True((int)_chain.Last("SessionVirtualizer")[0]! > 0);
        var dynamics = (SessionDynamics)_chain.Last("SessionDynamics")[0]!;
        Assert.True(dynamics.Limiter);
        Assert.False(dynamics.PreEqOn);

        _chain.Calls.Clear();
        _engine.Apply(p, new FxEnv());
        Assert.DoesNotContain(_chain.Names, n => n.StartsWith("Session", StringComparison.Ordinal));

        _engine.Apply(p.With(Toggle.Reverb, false), new FxEnv());
        Assert.Null(_chain.Last("SessionReverb")[0]);
        Assert.Equal(0, _chain.Count("SessionVirtualizer"));

        _engine.Apply(p.With(Toggle.Space, false), new FxEnv());
        Assert.Equal(0, _chain.Last("SessionVirtualizer")[0]);
        Assert.Null(_chain.Last("SessionDynamics")[0]);
    }

    [Fact]
    public void ASpeakerGetsNoVirtualizerAndANewEngineGetsTheSessionAgain()
    {
        var p = new Profile();
        _engine.Apply(p, new FxEnv(Speaker: true), DeviceClass.Speaker);
        Assert.Equal(0, _chain.Count("SessionVirtualizer"));
        Assert.NotNull(_engine.SessionNote);

        _chain.Calls.Clear();
        _chain.Generation++;
        _engine.Poll();
        Assert.Equal(1, _chain.Count("SessionReverb"));
        Assert.Equal(1, _chain.Count("SessionDynamics"));
    }
}
