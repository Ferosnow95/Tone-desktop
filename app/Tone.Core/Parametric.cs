namespace Tone.Core;

/// <summary>Coefficients and responses of the parametric EQ.</summary>
public static class Parametric
{
    /// <summary>b0, b1, b2, a1, a2 (normalised), RBJ cookbook.</summary>
    public static double[] Coeffs(PeqBand b, double fs = Biquad.Fs)
    {
        var c = b.Clamped();
        switch (c.Type)
        {
            case PeqType.Peak: return Biquad.Coeffs(FilterType.Pk, c.Freq, c.GainDb, c.Q, fs);
            case PeqType.LowShelf: return Biquad.Coeffs(FilterType.Lsc, c.Freq, c.GainDb, c.Q, fs);
            case PeqType.HighShelf: return Biquad.Coeffs(FilterType.Hsc, c.Freq, c.GainDb, c.Q, fs);
        }
        var w0 = 2 * Math.PI * Math.Min(c.Freq, (float)(fs / 2.2)) / fs;
        double cw = Math.Cos(w0), alpha = Math.Sin(w0) / (2 * c.Q);
        var a0 = 1 + alpha;
        var (b0, b1, b2) = c.Type switch
        {
            PeqType.LowPass => ((1 - cw) / 2, 1 - cw, (1 - cw) / 2),
            PeqType.HighPass => ((1 + cw) / 2, -(1 + cw), (1 + cw) / 2),
            _ => (1.0, -2 * cw, 1.0),
        };
        return [b0 / a0, b1 / a0, b2 / a0, -2 * cw / a0, (1 - alpha) / a0];
    }

    /// <summary>The bands that change anything on one side.</summary>
    public static List<PeqBand> Active(ParametricConfig c, bool left) => c.Bands.Take(ParametricConfig.MaxBands).Where(x =>
        x.On && (!x.Type.UsesGain() || Math.Abs(x.GainDb) > 1e-3f) &&
        (x.Channel == PeqChannel.Both || x.Channel == (left ? PeqChannel.Left : PeqChannel.Right))).ToList();

    /// <summary>Magnitude in dB of one channel at f; the curve to draw.</summary>
    public static float ResponseDb(ParametricConfig c, float f, bool left, double fs = Biquad.Fs)
    {
        var s = 0f;
        foreach (var b in Active(c, left)) s += Biquad.MagDb(Coeffs(b, fs), f, fs);
        return s;
    }

    /// <summary>Both channels averaged, sampled onto the 30 bands.</summary>
    public static float[] ToGrid(ParametricConfig c)
    {
        var l = Active(c, true).Select(x => Coeffs(x)).ToArray();
        var r = Active(c, false).Select(x => Coeffs(x)).ToArray();
        if (l.Length == 0 && r.Length == 0) return Grid.Zeros();
        return Grid.BandAverage(f =>
        {
            var s = 0f;
            foreach (var k in l) s += Biquad.MagDb(k, f);
            foreach (var k in r) s += Biquad.MagDb(k, f);
            return Math.Clamp(s / 2f, -60f, 60f);
        });
    }

    /// <summary>The ten graphic bands as peak filters, solved until the summed response matches the sliders.</summary>
    public static EqList<PeqBand> FromGraphic(IReadOnlyList<float> gains)
    {
        const float q = 1.41f;
        var g = Enumerable.Range(0, 10).Select(i => i < gains.Count ? gains[i] : 0f).ToArray();
        var want = (float[])g.Clone();
        EqList<PeqBand> Bands() => Enumerable.Range(0, 10).Select(i => new PeqBand(PeqType.Peak, EqMath.Freqs[i], g[i], q)).ToEqList();
        for (var n = 0; n < 30; n++)
            for (var i = 0; i < 10; i++)
            {
                var got = ResponseDb(new ParametricConfig(true, Bands()), EqMath.Freqs[i], true);
                g[i] = Math.Clamp(g[i] + (want[i] - got), -PeqBand.GainMax, PeqBand.GainMax);
            }
        return Bands().Select(b => b with { GainDb = J.Round(b.GainDb * 100) / 100f }).ToEqList();
    }
}
