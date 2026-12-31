namespace Tone.Core;

/// <summary>Hann-windowed radix-2 FFT giving the amplitude per bin; a full-scale sine reads about 1.</summary>
public sealed class SpectrumFft
{
    public int Size { get; }
    public float[] Magnitudes { get; }
    private readonly float[] _window, _cos, _sin, _re, _im;
    private readonly int[] _reversed;

    public SpectrumFft(int size = 4096)
    {
        if (size < 4 || (size & (size - 1)) != 0) throw new ArgumentException("size must be a power of two");
        Size = size;
        _window = Enumerable.Range(0, size).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size))).ToArray();
        _cos = Enumerable.Range(0, size / 2).Select(i => (float)Math.Cos(2 * Math.PI * i / size)).ToArray();
        _sin = Enumerable.Range(0, size / 2).Select(i => (float)Math.Sin(2 * Math.PI * i / size)).ToArray();
        var bits = System.Numerics.BitOperations.Log2((uint)size);
        _reversed = Enumerable.Range(0, size).Select(i => { var r = 0; for (var b = 0; b < bits; b++) r |= ((i >> b) & 1) << (bits - 1 - b); return r; }).ToArray();
        _re = new float[size]; _im = new float[size];
        Magnitudes = new float[size / 2 + 1];
    }

    public float[] Analyze(float[] samples)
    {
        float[] re = _re, im = _im;
        for (var i = 0; i < Size; i++) { var j = _reversed[i]; re[j] = samples[i] * _window[i]; im[j] = 0f; }
        for (var len = 2; len <= Size; len *= 2)
        {
            int half = len / 2, step = Size / len;
            for (var start = 0; start < Size; start += len)
                for (var k = 0; k < half; k++)
                {
                    float c = _cos[k * step], s = _sin[k * step];
                    int a = start + k, b = a + half;
                    var tr = re[b] * c + im[b] * s;
                    var ti = im[b] * c - re[b] * s;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                }
        }
        // the Hann window halves the amplitude, and a sine is split over two halves of the transform
        for (var k = 0; k < Magnitudes.Length; k++) Magnitudes[k] = J.Hypot(re[k], im[k]) * 4f / Size;
        return Magnitudes;
    }
}

/// <summary>
/// Turns FFT bin amplitudes into log-spaced band levels 0..1. A band holding bins takes the loudest of them; where the bins
/// are coarser than the band the level is interpolated. A 3 dB per octave tilt keeps music from leaning on the low end.
/// </summary>
public static class SpectrumBands
{
    public const int Count = 56;
    public const float LoHz = 20f, HiHz = 20000f, FloorDb = -72f, CeilDb = -9f;

    public static float Edge(int i) => LoHz * J.Pow(HiHz / LoHz, i / (float)Count);
    private static readonly float[] Edges = Enumerable.Range(0, Count + 1).Select(Edge).ToArray();
    private static readonly float[] TiltDb = Enumerable.Range(0, Count).Select(i => 3f * (J.Ln(J.Sqrt(Edge(i) * Edge(i + 1)) / 1000f) / J.Ln(2f))).ToArray();
    public static int BandOf(float hz) => Math.Clamp((int)(J.Ln(hz / LoHz) / J.Ln(HiHz / LoHz) * Count), 0, Count - 1);

    public static void Map(float[] magnitudes, float binHz, float[] o)
    {
        var last = magnitudes.Length - 1;
        for (var b = 0; b < Count; b++)
        {
            var first = (int)MathF.Ceiling(Edges[b] / binHz);
            var end = (int)MathF.Ceiling(Edges[b + 1] / binHz);
            var amp = 0f;
            if (end > first)
            {
                for (var k = first; k < Math.Min(end, last + 1); k++) if (magnitudes[k] > amp) amp = magnitudes[k];
            }
            else
            {
                var at = J.Sqrt(Edges[b] * Edges[b + 1]) / binHz;
                var k = (int)at;
                if (k < last) amp = magnitudes[k] + (magnitudes[k + 1] - magnitudes[k]) * (at - k);
            }
            o[b] = amp <= 1e-7f ? 0f : Math.Clamp((20f * J.Log10(amp) + TiltDb[b] - FloorDb) / (CeilDb - FloorDb), 0f, 1f);
        }
    }
}

/// <summary>Display-rate smoothing of the band levels with a falling peak marker.</summary>
public sealed class SpectrumSmoother(int bands = SpectrumBands.Count)
{
    public float[] Level { get; } = new float[bands];
    public float[] Peak { get; } = new float[bands];

    /// <summary>speed 1..10. Returns false once nothing is visibly moving.</summary>
    public bool Step(float[] target, float dt, int speed)
    {
        var k = 1f - J.Exp(-dt * speed * 4f);
        var moving = false;
        for (var i = 0; i < Level.Length; i++)
        {
            float before = Level[i], peakBefore = Peak[i];
            var v = before + (target[i] - before) * (target[i] > before ? Math.Min(1f, k * 2.2f) : k);
            if (v < .002f && target[i] == 0f) v = 0f;
            Level[i] = v;
            Peak[i] = Math.Max(v, peakBefore - dt * .22f);
            if (Math.Abs(v - before) > .0005f || Math.Abs(Peak[i] - peakBefore) > .0005f) moving = true;
        }
        return moving;
    }

    public void Snap(float[] target)
    {
        for (var i = 0; i < Level.Length; i++) { Level[i] = target[i]; Peak[i] = Math.Min(1f, target[i] + .06f); }
    }
}
