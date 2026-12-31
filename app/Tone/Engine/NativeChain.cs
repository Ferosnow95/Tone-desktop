using System.Runtime.InteropServices;
using Tone.Core;

namespace Tone.Engine;

/// <summary>What the chain says about itself, for the interface.</summary>
public sealed record ChainInfo(
    int Rate, int Channels, bool Ready, bool EngineMissing, bool Invalid, int MissedBlocks, float LoadPercent, int DelayFrames,
    int CompanderFrames = 0);

/// <summary>The native chain over tone_chain_*. Every call belongs to one control thread.</summary>
public sealed unsafe partial class NativeChain : INativeChain
{
    private const string Dll = "ToneEngine";
    private const int Ok = 0;
    public const int MaxTap = 8192;

    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        public uint Generation;
        public int Rate, Channels, EngineReady, EngineError, Invalid, MissedBlocks;
        public float LoadPercent;
        public int DelayFrames, CompanderFrames;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Reverb
    {
        public int RoomMb, RoomHfMb, DecayMs, DecayHfRatio, ReflectionsMb, ReflectionsDelayMs, ReverbMb, ReverbDelayMs, Diffusion, Density;
    }

    private const int EqBands = 30, MbcBands = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct Mbc
    {
        public int Enabled;
        public float CutoffHz, AttackMs, ReleaseMs, Ratio, ThresholdDb, KneeDb, NoiseGateDb, ExpanderRatio, PreGainDb, PostGainDb;
    }

    [System.Runtime.CompilerServices.InlineArray(MbcBands)]
    private struct MbcArray { private Mbc _band; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Dynamics
    {
        public fixed float InputGainDb[2];
        public int PreEqOn;
        public fixed float PreCutoffHz[EqBands];
        public fixed float PreGainDb[EqBands];
        public int MbcOn;
        public MbcArray Mbc;
        public int PostEqOn;
        public fixed float PostCutoffHz[EqBands];
        public fixed float PostGainDb[EqBands];
        public int LimiterOn;
        public float LimiterAttackMs, LimiterReleaseMs, LimiterRatio, LimiterThresholdDb, LimiterPostGainDb;
    }

    [LibraryImport(Dll)] private static partial int tone_chain_status(out Info status);
    [LibraryImport(Dll)] private static partial int tone_chain_set_gain(float left, float right);
    [LibraryImport(Dll)] private static partial int tone_chain_set_filters(double* left, int leftCount, double* right, int rightCount);
    [LibraryImport(Dll)] private static partial int tone_chain_gate(int on, int timeoutMs, out int acked);
    [LibraryImport(Dll)] private static partial int tone_chain_compare(int on);
    [LibraryImport(Dll)] private static partial int tone_chain_take_peaks(float* out6);
    [LibraryImport(Dll)] private static partial int tone_chain_limiter_reduction(out float db);
    [LibraryImport(Dll)] private static partial int tone_chain_read_tap(float* output, int frames, out int written);
    [LibraryImport(Dll)] private static partial int tone_chain_set_limiter(float threshold, float release);
    [LibraryImport(Dll)] private static partial int tone_chain_set_limiter_true_peak(int enable);
    [LibraryImport(Dll)] private static partial int tone_chain_set_post_gain(float db);
    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf8)] private static partial int tone_chain_set_graphic_eq(int enable, string eq);
    [LibraryImport(Dll)] private static partial int tone_chain_set_convolver(int enable, float* ir, int length, int channels, int frames);
    [LibraryImport(Dll)] private static partial int tone_chain_load_hrtf_blobs(byte* shortFlac, nuint shortLength, byte* longFlac, nuint longLength);
    [LibraryImport(Dll)] private static partial int tone_chain_set_crossfeed(int enable, int mode, int fcut, int feed);
    [LibraryImport(Dll)] private static partial int tone_chain_set_reverb(int enable, int preset);
    [LibraryImport(Dll)] private static partial int tone_chain_set_stereo_enhancement(int enable, float level);
    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf8)] private static partial int tone_chain_set_vdc(int enable, string contents);
    [LibraryImport(Dll)] private static partial int tone_chain_set_compander(int enable, float timeConstant, int granularity, int resolution, double* bands, int count);
    [LibraryImport(Dll)] private static partial int tone_chain_set_vacuum_tube(int enable, float level);
    [LibraryImport(Dll)] private static partial int tone_chain_set_virtual_bass(int enable, float strength, float cutoff);
    [LibraryImport(Dll)] private static partial int tone_chain_set_dynamic_loudness(int enable, double reference, double strength);
    [LibraryImport(Dll)] private static partial int tone_chain_set_dynamic_loudness_volume_attenuation(double db);
    [LibraryImport(Dll)] private static partial int tone_chain_set_ear_safety(int enable, int autoGuard, int spikeGuard, double maxSpl, double ceiling);
    [LibraryImport(Dll)] private static partial int tone_chain_set_ear_safety_volume(double db);
    [LibraryImport(Dll)] private static partial int tone_chain_set_ear_safety_speaker_paused(int paused);
    [LibraryImport(Dll)] private static partial int tone_chain_get_ear_safety(out float dba, out float reduction);
    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int tone_chain_set_liveprog(int slot, int enable, string script, out int code, byte* error, int capacity);
    [LibraryImport(Dll)] private static partial int tone_chain_take_liveprog_invalid(int slot, out int invalid);
    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int tone_chain_read_impulse_response(string path, int rate, int* info4, int mode, int* advanced6, out float* data);
    [LibraryImport(Dll)] private static partial int tone_chain_free_buffer(float* buffer);
    [LibraryImport(Dll)] private static partial int tone_chain_set_session_reverb(Reverb* reverb, int on);
    [LibraryImport(Dll)] private static partial int tone_chain_set_session_virtualizer(int on, int strength);
    [LibraryImport(Dll)] private static partial int tone_chain_set_session_dynamics(Dynamics* dynamics, int on);

    public ChainInfo Read()
    {
        if (tone_chain_status(out var s) != Ok) return new ChainInfo(48000, 2, false, false, false, 0, 0, 0);
        return new ChainInfo(s.Rate, s.Channels, s.EngineReady != 0, s.EngineError != 0, s.Invalid != 0, s.MissedBlocks, s.LoadPercent, s.DelayFrames, s.CompanderFrames);
    }

    public ChainStatus Status() => tone_chain_status(out var s) == Ok
        ? new ChainStatus(unchecked((int)s.Generation), s.Rate, s.EngineReady != 0, s.Invalid != 0)
        : new ChainStatus(0, 48000, false);

    public void SetGain(float leftDb, float rightDb) => tone_chain_set_gain(leftDb, rightDb);

    public void SetFilters(IReadOnlyList<IReadOnlyList<double>> left, IReadOnlyList<IReadOnlyList<double>> right)
    {
        // the chain takes at most 128 per side
        var l = left.Take(128).SelectMany(x => x).ToArray();
        var r = right.Take(128).SelectMany(x => x).ToArray();
        fixed (double* pl = l, pr = r) tone_chain_set_filters(pl, l.Length / 5, pr, r.Length / 5);
    }

    public bool Gate(bool on, int timeoutMs) => tone_chain_gate(on ? 1 : 0, timeoutMs, out var acked) == Ok && acked != 0;
    public void Compare(bool on) => tone_chain_compare(on ? 1 : 0);
    public float LimiterGainReductionDb() => tone_chain_limiter_reduction(out var db) == Ok ? db : 0f;

    /// <summary>Linear peaks since the last call: input L R, before the limiter L R, output L R.</summary>
    public bool TakePeaks(float[] six)
    {
        fixed (float* p = six) return tone_chain_take_peaks(p) == Ok;
    }

    /// <summary>The last frames of output as interleaved stereo; returns how many.</summary>
    public int ReadTap(float[] stereo)
    {
        fixed (float* p = stereo) return tone_chain_read_tap(p, Math.Min(stereo.Length / 2, MaxTap), out var n) == Ok ? n : 0;
    }

    private static int B(bool on) => on ? 1 : 0;

    public bool SetSessionReverb(ReverbParams? p)
    {
        if (p == null) return tone_chain_set_session_reverb(null, 0) == Ok;
        var r = new Reverb
        {
            RoomMb = p.RoomMb, RoomHfMb = p.RoomHfMb, DecayMs = p.DecayMs, DecayHfRatio = p.DecayHfRatio, ReflectionsMb = p.ReflectionsMb,
            ReflectionsDelayMs = p.ReflectionsDelayMs, ReverbMb = p.ReverbMb, ReverbDelayMs = p.ReverbDelayMs, Diffusion = p.Diffusion, Density = p.Density,
        };
        return tone_chain_set_session_reverb(&r, 1) == Ok;
    }

    public bool SetSessionVirtualizer(int strength) => tone_chain_set_session_virtualizer(B(strength > 0), strength) == Ok;

    public bool SetSessionDynamics(SessionDynamics? s)
    {
        if (s == null) return tone_chain_set_session_dynamics(null, 0) == Ok;
        var d = new Dynamics
        {
            PreEqOn = B(s.PreEqOn), MbcOn = B(s.Mbc.On), PostEqOn = B(s.PostEqOn), LimiterOn = B(s.Limiter),
            LimiterAttackMs = s.LimiterCfg.AttackMs, LimiterReleaseMs = s.LimiterCfg.ReleaseMs, LimiterRatio = s.LimiterCfg.Ratio,
            LimiterThresholdDb = s.LimiterCfg.ThresholdDb, LimiterPostGainDb = s.LimiterCfg.PostGainDb,
        };
        d.InputGainDb[0] = s.InputGainsDb[0];
        d.InputGainDb[1] = s.InputGainsDb[1];
        for (var i = 0; i < EqBands; i++)
        {
            d.PreCutoffHz[i] = d.PostCutoffHz[i] = s.CutoffsHz[i];
            d.PreGainDb[i] = s.PreGainsDb[i];
            d.PostGainDb[i] = s.PostGainsDb[i];
        }
        for (var i = 0; i < MbcBands && i < s.Mbc.Bands.Count; i++)
        {
            var b = s.Mbc.Bands[i];
            d.Mbc[i] = new Mbc
            {
                Enabled = B(b.Enabled), CutoffHz = b.CutoffHz, AttackMs = b.AttackMs, ReleaseMs = b.ReleaseMs, Ratio = b.Ratio,
                ThresholdDb = b.ThresholdDb, KneeDb = b.KneeDb, NoiseGateDb = b.NoiseGateDb, ExpanderRatio = b.ExpanderRatio,
                PreGainDb = b.PreGainDb, PostGainDb = b.PostGainDb,
            };
        }
        return tone_chain_set_session_dynamics(&d, 1) == Ok;
    }

    public bool SetLimiter(float thresholdDb, float releaseMs) => tone_chain_set_limiter(thresholdDb, releaseMs) == Ok;
    public bool SetLimiterTruePeak(bool enable) => tone_chain_set_limiter_true_peak(B(enable)) == Ok;
    public bool SetPostGain(float gainDb) => tone_chain_set_post_gain(gainDb) == Ok;
    public bool SetGraphicEq(bool enable, string graphicEq) => tone_chain_set_graphic_eq(B(enable), graphicEq) == Ok;

    public bool SetConvolver(bool enable, float[] impulseResponse, int channels, int frames)
    {
        fixed (float* p = impulseResponse) return tone_chain_set_convolver(B(enable), p, impulseResponse.Length, channels, frames) == Ok;
    }

    public bool LoadHrtfBlobs(byte[] shortFlac, byte[] longFlac)
    {
        fixed (byte* s = shortFlac, l = longFlac) return tone_chain_load_hrtf_blobs(s, (nuint)shortFlac.Length, l, (nuint)longFlac.Length) == Ok;
    }

    public bool SetCrossfeed(bool enable, int mode, int customFcut, int customFeed) => tone_chain_set_crossfeed(B(enable), mode, customFcut, customFeed) == Ok;
    public bool SetReverb(bool enable, int preset) => tone_chain_set_reverb(B(enable), preset) == Ok;
    public bool SetStereoEnhancement(bool enable, float level) => tone_chain_set_stereo_enhancement(B(enable), level) == Ok;
    public bool SetVdc(bool enable, string vdcContents) => tone_chain_set_vdc(B(enable), vdcContents) == Ok;

    public bool SetCompander(bool enable, float timeConstant, int granularity, int tfResolution, double[] bands)
    {
        fixed (double* p = bands) return tone_chain_set_compander(B(enable), timeConstant, granularity, tfResolution, p, bands.Length) == Ok;
    }

    public bool SetVacuumTube(bool enable, float levelDb) => tone_chain_set_vacuum_tube(B(enable), levelDb) == Ok;
    public bool SetVirtualBass(bool enable, float strength, float cutoffHz) => tone_chain_set_virtual_bass(B(enable), strength, cutoffHz) == Ok;
    public bool SetDynamicLoudness(bool enable, double referenceSpl, double strength) => tone_chain_set_dynamic_loudness(B(enable), referenceSpl, strength) == Ok;
    public void SetDynamicLoudnessVolumeAttenuation(double attenuationDb) => tone_chain_set_dynamic_loudness_volume_attenuation(attenuationDb);

    public bool SetEarSafety(bool enable, bool autoGuard, bool spikeGuard, double maxSplDb, double ceilingDba) =>
        tone_chain_set_ear_safety(B(enable), B(autoGuard), B(spikeGuard), maxSplDb, ceilingDba) == Ok;

    public void SetEarSafetyVolume(double volumeDb) => tone_chain_set_ear_safety_volume(volumeDb);
    public void SetEarSafetySpeakerPaused(bool paused) => tone_chain_set_ear_safety_speaker_paused(B(paused));
    public float EarSafetyEstimatedDba() => tone_chain_get_ear_safety(out var dba, out _) == Ok ? dba : 0f;
    public float EarSafetyReductionDb() => tone_chain_get_ear_safety(out _, out var r) == Ok ? r : 0f;

    public ScriptResult SetLiveprog(int slot, bool enable, string id, string script)
    {
        var error = new byte[512];
        fixed (byte* p = error)
        {
            var sent = tone_chain_set_liveprog(slot, B(enable), script, out var code, p, error.Length) == Ok;
            var message = Marshal.PtrToStringUTF8((nint)p);
            return new ScriptResult(sent, sent ? code : 0, string.IsNullOrEmpty(message) ? null : message);
        }
    }

    public bool TakeLiveprogInvalid(int slot) => tone_chain_take_liveprog_invalid(slot, out var invalid) == Ok && invalid != 0;

    public ImpulseResponse? ReadImpulseResponse(string path, int targetRate, int mode, int[] parameters)
    {
        var info = stackalloc int[4];
        fixed (int* a = parameters)
        {
            if (tone_chain_read_impulse_response(path, targetRate, info, mode, a, out var data) != Ok || data == null) return null;
            try
            {
                int channels = info[0], frames = info[1];
                if (channels <= 0 || frames <= 0 || (long)channels * frames > 1 << 26) return null;
                return new ImpulseResponse(new ReadOnlySpan<float>(data, channels * frames).ToArray(), channels, frames);
            }
            finally { tone_chain_free_buffer(data); }
        }
    }
}
