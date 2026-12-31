namespace Tone.Core;

/// <summary>Level normalisation of impulse responses: the loudest frequency of the loudest channel ends up at 0 dB.</summary>
public static class IrNorm
{
    private const int MaxPoints = 1 << 20;

    /// <summary>Scales interleaved ir in place and returns the gain used.</summary>
    public static float Normalise(float[] ir, int channels, int frames)
    {
        if (channels <= 0 || frames <= 0 || (long)channels * frames > ir.Length) return 1f;
        var n = 1024;
        while (n < frames && n < MaxPoints) n *= 2;
        // at least twice the length, so peaks between the points are not missed
        if (n < MaxPoints) n *= 2;
        double[] re = new double[n], im = new double[n];
        var peak = 0.0;
        for (var ch = 0; ch < channels; ch++)
        {
            Array.Clear(re); Array.Clear(im);
            for (var f = 0; f < Math.Min(frames, n); f++) re[f] = ir[f * channels + ch];
            Fft(re, im);
            for (var i = 0; i <= n / 2; i++) peak = Math.Max(peak, re[i] * re[i] + im[i] * im[i]);
        }
        if (!(peak > 1e-20) || double.IsInfinity(peak)) return 1f;
        var g = (float)(1.0 / Math.Sqrt(peak));
        for (var i = 0; i < channels * frames; i++) ir[i] *= g;
        return g;
    }

    private static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        var j = 0;
        for (var i = 1; i < n; i++)
        {
            var bit = n >> 1;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j |= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var len = 2; len <= n; len *= 2)
        {
            var a = -2 * Math.PI / len;
            double wr = Math.Cos(a), wi = Math.Sin(a);
            for (var i = 0; i < n; i += len)
            {
                double cr = 1.0, ci = 0.0;
                for (var k = 0; k < len / 2; k++)
                {
                    int p = i + k, q = p + len / 2;
                    double tr = re[q] * cr - im[q] * ci, ti = re[q] * ci + im[q] * cr;
                    re[q] = re[p] - tr; im[q] = im[p] - ti;
                    re[p] += tr; im[p] += ti;
                    var nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                }
            }
        }
    }
}
