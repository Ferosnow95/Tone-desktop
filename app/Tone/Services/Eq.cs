namespace Tone.Services;

/// <summary>EQ curve presets, AutoEQ mapping and the chain response used by the Effects page.</summary>
public static class Eq
{
    public static readonly float[] IsoBands31 =
    [
        20, 25, 31.5f, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800,
        1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 16000, 20000,
    ];

    public static readonly string[] Curves = ["Flat", "V", "U", "Custom"];
    public static readonly int[] BandCounts = [5, 10, 15, 20, 31];

    public const float MinGain = -12f;
    public const float MaxGain = 12f;

    /// <summary>Gains for a named curve at the given band frequencies.</summary>
    public static float[] CurveGains(string curve, IReadOnlyList<float> freqs)
    {
        var g = new float[freqs.Count];
        for (int i = 0; i < freqs.Count; i++)
        {
            // Position on a log axis, 0 at 20 Hz, 1 at 20 kHz.
            double x = Math.Clamp(Math.Log10(Math.Max(freqs[i], 20) / 20.0) / 3.0, 0, 1);
            double d = Math.Abs(x - 0.5) * 2; // 0 at the centre, 1 at the edges
            g[i] = curve switch
            {
                "V" => (float)Math.Round(-3 + 9 * d * d, 1),
                "U" => (float)Math.Round(5 * Math.Pow(d, 3), 1),
                _ => 0f,
            };
        }
        return g;
    }

    /// <summary>Linear interpolation on a log frequency axis.</summary>
    public static float Interpolate(IReadOnlyList<float> freqs, IReadOnlyList<float> gains, float f)
    {
        if (freqs.Count == 0)
        {
            return 0;
        }
        if (f <= freqs[0])
        {
            return gains[0];
        }
        for (int i = 1; i < freqs.Count; i++)
        {
            if (f <= freqs[i])
            {
                double t = (Math.Log(f) - Math.Log(freqs[i - 1])) / (Math.Log(freqs[i]) - Math.Log(freqs[i - 1]));
                return (float)(gains[i - 1] + t * (gains[i] - gains[i - 1]));
            }
        }
        return gains[^1];
    }

    /// <summary>Harman over-ear target (2018), relative to 1 kHz, sampled at the ISO bands.</summary>
    public static readonly float[] HarmanTarget =
    [
        6.0f, 6.2f, 6.3f, 6.2f, 5.8f, 5.2f, 4.2f, 3.1f, 2.0f, 1.0f, 0.3f, -0.2f, -0.5f, -0.7f, -0.6f, -0.4f, -0.2f,
        0f, 0.5f, 1.6f, 3.3f, 5.6f, 7.4f, 8.0f, 6.4f, 3.6f, 1.8f, 0.4f, -1.8f, -4.0f, -8.0f,
    ];

    /// <summary>AutoEQ curve shifted so 1 kHz sits at 0 dB; its overall level is handled by the preamp.</summary>
    public static float[] NormalizedCorrection(float[] c)
    {
        float at1k = c.Length == IsoBands31.Length ? c[17] : 0f;
        return c.Select(v => v - at1k).ToArray();
    }

    /// <summary>Suggested preamp for a correction: enough cut to keep its largest boost from clipping.</summary>
    public static float SuggestedPreamp(float[] c) => -Math.Max(0f, NormalizedCorrection(c).Max());

    /// <summary>
    /// Approximate combined response of the chain at the ISO bands: the EQ curve, the AutoEQ correction
    /// and the Bass effect's shelf. Good enough for the live preview; it is not a measurement.
    /// </summary>
    public static float[] ChainResponse(OutputProfile p, IReadOnlyList<float> bandFreqs)
    {
        var r = new float[IsoBands31.Length];
        float bass = p.EffectOn[4] ? p.Effects[4] * 0.8f : 0f;
        for (int i = 0; i < r.Length; i++)
        {
            float f = IsoBands31[i];
            float v = bandFreqs.Count == p.EqGains.Length ? Interpolate(bandFreqs, p.EqGains, f) * p.EqDepth : 0f;
            if (p.AutoEqOn && p.AutoEqCorrection is { Length: 31 } c)
            {
                v += NormalizedCorrection(c)[i] + p.AutoEqPreamp;
            }
            v += bass / (1 + MathF.Pow(f / 90f, 2));
            r[i] = v;
        }
        return r;
    }

    /// <summary>Final gains to send to the engine: the user's EQ plus the AutoEQ correction, clamped.</summary>
    public static float[] EngineGains(OutputProfile p, IReadOnlyList<float> bandFreqs)
    {
        var g = new float[p.EqGains.Length];
        for (int i = 0; i < g.Length; i++)
        {
            float v = p.EqGains[i] * p.EqDepth;
            if (p.AutoEqOn && p.AutoEqCorrection is { Length: 31 } c && i < bandFreqs.Count)
            {
                v += Interpolate(IsoBands31, NormalizedCorrection(c), bandFreqs[i]);
            }
            g[i] = Math.Clamp(v, MinGain, MaxGain);
        }
        return g;
    }

    /// <summary>Band centres for a chain with <paramref name="count"/> bands: the engine's when it uses that count, else log-spaced.</summary>
    public static float[] FrequenciesFor(int count)
    {
        var engine = OutputState.BandFrequencies();
        if (engine.Length == count)
        {
            return engine;
        }
        var f = new float[count];
        for (int i = 0; i < count; i++)
        {
            f[i] = (float)Math.Round(31.25 * Math.Pow(16000 / 31.25, count == 1 ? 0 : i / (double)(count - 1)));
        }
        return f;
    }

    public static string FormatFrequency(float hz) =>
        hz >= 1000 ? (hz / 1000f).ToString(hz % 1000 == 0 ? "0" : "0.#") + "k" : hz.ToString("0");
}
