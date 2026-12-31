namespace Tone.Core;

/// <summary>
/// What the chain reports. Generation goes up whenever the engine instance was rebuilt, so everything must be sent again.
/// </summary>
public sealed record ChainStatus(int Generation, int SampleRate, bool Ready = true, bool Invalid = false);

/// <summary>The engine's answer to a script: whether it was taken, the compile code (above 0 is good) and the error text.</summary>
public sealed record ScriptResult(bool Sent, int Code, string? Message = null);

/// <summary>What Tone writes to DynamicsProcessing on its output session (SessionChain.kt).</summary>
public sealed record SessionDynamics(
    EqList<float> InputGainsDb, bool PreEqOn, EqList<float> CutoffsHz, EqList<float> PreGainsDb, MbcPlan Mbc,
    bool PostEqOn, EqList<float> PostGainsDb, bool Limiter, LimiterCfg LimiterCfg)
{
    public static SessionDynamics? From(EffectPlan p) => !p.DpOn ? null : new(
        p.InputGainsDb.Select(g => Math.Clamp(g, -60f, 30f)).ToEqList(), p.EqStageOn, p.EqEdges.ToEqList(), p.EqGains.ToEqList(), p.Mbc,
        p.PostStageOn, p.PostGains.ToEqList(), p.Limiter, p.LimiterCfg);
}

public sealed record ImpulseResponse(float[] Samples, int Channels, int Frames);

/// <summary>The native chain, driven from one control thread. A false return means the engine refused the settings.</summary>
public interface INativeChain
{
    ChainStatus Status();

    /// <summary>Gain ahead of the engine, ramped.</summary>
    void SetGain(float leftDb, float rightDb);
    /// <summary>Exact filters per channel as b0, b1, b2, a1, a2; a new set is crossfaded in.</summary>
    void SetFilters(IReadOnlyList<IReadOnlyList<double>> left, IReadOnlyList<IReadOnlyList<double>> right);
    /// <summary>Fades to the unprocessed signal (on) or back; returns whether the audio thread confirmed it in time.</summary>
    bool Gate(bool on, int timeoutMs);
    void Compare(bool on);
    float LimiterGainReductionDb();

    /// <summary>
    /// The session effects after the engine; null or 0 switches one off. False means there is no engine to take them,
    /// or its rate is above 192 kHz.
    /// </summary>
    bool SetSessionReverb(ReverbParams? reverb);
    bool SetSessionVirtualizer(int strength);
    bool SetSessionDynamics(SessionDynamics? dynamics);

    bool SetLimiter(float thresholdDb, float releaseMs);
    bool SetLimiterTruePeak(bool enable);
    bool SetPostGain(float gainDb);
    bool SetGraphicEq(bool enable, string graphicEq);
    bool SetConvolver(bool enable, float[] impulseResponse, int channels, int frames);
    bool LoadHrtfBlobs(byte[] shortFlac, byte[] longFlac);
    bool SetCrossfeed(bool enable, int mode, int customFcut, int customFeed);
    bool SetReverb(bool enable, int preset);
    bool SetStereoEnhancement(bool enable, float level);
    bool SetVdc(bool enable, string vdcContents);
    /// <summary>bands holds seven frequencies followed by seven gains.</summary>
    bool SetCompander(bool enable, float timeConstant, int granularity, int tfResolution, double[] bands);
    bool SetVacuumTube(bool enable, float levelDb);
    bool SetVirtualBass(bool enable, float strength, float cutoffHz);
    bool SetDynamicLoudness(bool enable, double referenceSpl, double strength);
    void SetDynamicLoudnessVolumeAttenuation(double attenuationDb);
    bool SetEarSafety(bool enable, bool autoGuard, bool spikeGuard, double maxSplDb, double ceilingDba);
    void SetEarSafetyVolume(double volumeDb);
    void SetEarSafetySpeakerPaused(bool paused);
    float EarSafetyEstimatedDba();
    float EarSafetyReductionDb();
    ScriptResult SetLiveprog(int slot, bool enable, string id, string script);
    bool TakeLiveprogInvalid(int slot);
    ImpulseResponse? ReadImpulseResponse(string path, int targetRate, int mode, int[] parameters);
}
