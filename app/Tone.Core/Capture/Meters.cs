namespace Tone.Core;

/// <summary>How far the output volume is below full, as RootlessJamesDSP/TarnDSP derive it (GPL-3.0).</summary>
public static class VolumeMath
{
    /// <summary>Attenuation in positive dB for (dynamic loudness, level estimate). streamDb may be NaN when unknown.</summary>
    public static (double Loudness, double Safety) Attenuation(int index, int max, float streamDb)
    {
        if (index <= 0 || (float.IsInfinity(streamDb) && streamDb < 0)) return (0.0, 90.0);
        if (index >= max) return (0.0, 0.0);
        var db = float.IsFinite(streamDb) && streamDb <= 0f ? -streamDb : (1.0 - (double)index / Math.Max(max, 1)) * 40.0;
        return (Math.Clamp(db, 0.0, 45.0), Math.Clamp(db, 0.0, 90.0));
    }
}

/// <summary>One reading of the meters. Index 0 is left, 1 is right; levels are dBFS.</summary>
public sealed record MeterSnapshot(
    float[] Input, float[] BeforeLimiter, float[] Output,
    /// <summary>Before-limiter peak held for <see cref="MeterMath.HoldMs"/>.</summary>
    float[] Hold, bool[] Clip, float ReductionDb, int Underruns,
    /// <summary>Largest amount by which either channel went over full scale since the last reset.</summary>
    float ExcessDb);

/// <summary>Peak hold and clip lights. Fed with linear peaks; not thread safe.</summary>
public sealed class MeterMath
{
    public const long HoldMs = 1500;
    private readonly float[] _hold = [-120f, -120f];
    private readonly long[] _holdAt = new long[2];
    private readonly long[] _clipAt = [long.MinValue / 2, long.MinValue / 2];
    private float _excess;

    public MeterSnapshot Update(long now, float[] input, float[] pre, float[] output, float reductionDb, int underruns)
    {
        float[] preDb = [BlockMath.Db(pre[0]), BlockMath.Db(pre[1])];
        for (var ch = 0; ch < 2; ch++)
        {
            if (preDb[ch] >= _hold[ch] || now - _holdAt[ch] > HoldMs) { _hold[ch] = preDb[ch]; _holdAt[ch] = now; }
            if (pre[ch] >= 1f) { _clipAt[ch] = now; _excess = Math.Max(_excess, preDb[ch]); }
        }
        return new MeterSnapshot(input.Select(BlockMath.Db).ToArray(), preDb, output.Select(BlockMath.Db).ToArray(), (float[])_hold.Clone(),
            [now - _clipAt[0] <= HoldMs, now - _clipAt[1] <= HoldMs], reductionDb, underruns, _excess);
    }

    public void Reset()
    {
        _hold[0] = _hold[1] = -120f; _holdAt[0] = _holdAt[1] = 0; _clipAt[0] = _clipAt[1] = long.MinValue / 2; _excess = 0f;
    }
}

/// <summary>The level maths the interface needs; the sample processing itself is native.</summary>
public static class BlockMath
{
    public static float Linear(float db) => J.Pow(10f, db / 20f);
    public static float Db(float lin) => lin > 1e-6f ? 20f * J.Log10(lin) : -120f;

    /// <summary>Gain for the original in an A/B comparison: matches short-term RMS but never lifts its peak above full scale.</summary>
    public static float CompareGain(float processedMeanSquare, float originalMeanSquare, float originalPeak)
    {
        var match = originalMeanSquare > 1e-10f && processedMeanSquare > 1e-10f ? J.Sqrt(processedMeanSquare / originalMeanSquare) : 1f;
        return originalPeak > 0f ? Math.Min(match, 1f / originalPeak) : match;
    }
}
