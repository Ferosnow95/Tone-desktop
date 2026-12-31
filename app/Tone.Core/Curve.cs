namespace Tone.Core;

/// <summary>Reverb drawn next to the EQ curve: how far the tail's top end is rolled off, and the wet level scaled by decay.</summary>
public sealed record ReverbOverlay(float HfDamp, float Halo);

/// <summary>The total response with the preamp, in dB on <see cref="Grid"/>, the layers that make it up and the space effects.</summary>
public sealed record CurveData(float[] Total, IReadOnlyList<(string Name, float[] Db)> Layers, float PreampDb, ReverbOverlay? Reverb, string? VirtLabel)
{
    public static readonly CurveData Empty = new(Grid.Zeros(), [], 0f, null, null);
}

public static class CurveModel
{
    public static CurveData Build(EffectPlan plan)
    {
        var total = Enumerable.Range(0, Grid.N).Select(i =>
            (plan.EqStageOn ? plan.EqGains[i] : 0f) + (plan.PostStageOn ? plan.PostGains[i] : 0f) + plan.PreampDb).ToArray();
        var b = plan.Breakdown;
        var layers = new List<(string, float[])>();
        void Add(string n, float[] a) { if (a.Any(x => x != 0f)) layers.Add((n, a)); }
        if (plan.EqStageOn && b != null)
        {
            Add("EQ", b.User); Add("Bass", b.Bass); Add("AutoEQ", b.AutoEq);
            Add("Target", b.Target.Select((x, i) => x + b.Tilt[i]).ToArray()); Add("DDC", b.Ddc); Add("Parametric", b.Parametric);
        }
        if (plan.PostStageOn) Add("Warmth", plan.PostGains);
        var rv = plan.Reverb is { } r ? new ReverbOverlay(HfDamp(r.RoomHfMb), Halo(r)) : null;
        var virt = plan.Virt is { } v ? $"Virtualizer {(v.Binaural ? "binaural" : "speaker")} {v.Strength / 10}%" : null;
        return new CurveData(total, layers, plan.PreampDb, rv, virt);
    }

    public static float HfDamp(int roomHfMb) => Math.Clamp(-roomHfMb / 4000f, 0f, 1f);
    public static float Halo(ReverbParams p) => Halo(p.ReverbMb, p.DecayMs);
    public static float Halo(int reverbMb, int decayMs)
    {
        var wet = Math.Clamp((reverbMb + 6000) / 6000f, 0f, 1f);
        var decay = Math.Clamp((decayMs - 300) / 6700f, 0f, 1f);
        return wet * (0.4f + 0.6f * decay);
    }
    /// <summary>Peak absolute value, to pick the vertical scale.</summary>
    public static float Range(CurveData c)
    {
        var m = Math.Max(6f, c.Total.Max(Math.Abs));
        return m <= 12f ? 12f : m <= 18f ? 18f : 24f;
    }
}

/// <summary>A draggable point of the live graph.</summary>
public sealed record GraphPoint(int Index, float Freq, float GainDb, float? Q = null);

public static class GraphMath
{
    public const float LoHz = 20f, HiHz = 20000f;
    private static readonly float Span = J.Ln(HiHz / LoHz);

    public static List<GraphPoint> Points(IReadOnlyList<float> gains) =>
        Enumerable.Range(0, Math.Min(gains.Count, EqMath.Freqs.Length)).Select(i => new GraphPoint(i, EqMath.Freqs[i], gains[i])).ToList();

    public static float XFraction(float f) => J.Ln(f / LoHz) / Span;
    public static float FreqAt(float x) => LoHz * J.Pow(HiHz / LoHz, x);
    /// <summary>0 is the top of the graph, which spans plus and minus range dB.</summary>
    public static float YFraction(float db, float range) => .5f - db / (2f * range);
    public static float DbAt(float y, float range) => (.5f - y) * 2f * range;

    /// <summary>The vertical scale: 15 dB unless the response needs more.</summary>
    public static float Range(float[] total) => total.Max(Math.Abs) <= 14.5f ? 15f : 24f;

    /// <summary>The combined response at f, interpolated on a log frequency axis over the band grid; flat beyond its ends.</summary>
    public static float ResponseAt(float[] total, float f)
    {
        var c = Grid.Centers;
        if (f <= c[0]) return total[0];
        if (f >= c[^1]) return total[c.Length - 1];
        var i = 0;
        while (c[i + 1] < f) i++;
        var t = J.Ln(f / c[i]) / J.Ln(c[i + 1] / c[i]);
        return total[i] + (total[i + 1] - total[i]) * t;
    }

    /// <summary>The point whose square touch area contains the touch; where areas overlap the nearest wins. -1 when none.</summary>
    public static int Hit(float[] xs, float[] ys, float x, float y, float half)
    {
        var best = -1; var bd = float.MaxValue;
        for (var i = 0; i < xs.Length; i++)
        {
            float dx = x - xs[i], dy = y - ys[i];
            if (Math.Abs(dx) > half || Math.Abs(dy) > half) continue;
            var d = dx * dx + dy * dy;
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }

    public static float DragGain(float startGain, float startDb, float nowDb) => EqMath.ClampGain(startGain + nowDb - startDb);
}

/// <summary>The hero outlines as a radius (1 = nominal) by angle.</summary>
public static class HeroShapes
{
    public static readonly IReadOnlyList<string> Names = ["Cookie", "Pebble", "Clover", "Burst", "Ripple"];
    public const int Ripple = 4;
    /// <summary>0 would be a plain cosine, 1 sharp points.</summary>
    private const float BurstRound = .55f;

    public static float Radius(int shape, float q, float t, float e) => shape switch
    {
        0 => 1f + (.05f + .05f * e) * J.Cos(9f * q),
        1 => 1f + .07f * J.Sin(2f * q + t * .4f) + .05f * J.Sin(3f * q - t * .3f) + .04f * e,
        2 => .96f + (.13f + .04f * e) * J.Cos(4f * q),
        // sixteen points: a triangle wave with its tips and valleys rounded off alike
        3 => .97f + (.07f + .07f * e) * J.Asin(-BurstRound * J.Cos(16f * q)) / J.Asin(BurstRound),
        _ => 1f + .02f * e,
    };
}

/// <summary>Mirrored bars from the spectrum bands, doubling as the Space amount control.</summary>
public static class VizMath
{
    public const int Bars = 36, KeyStep = 2;

    public static int AmountAt(float x, float width) => width <= 0f ? 0 : J.Round(Math.Clamp(x / width, 0f, 1f) * 100);
    public static int Step(int amount, int steps) => Math.Clamp(amount + steps * KeyStep, 0, 100);
    public static int Band(int bar, int bars, int bands) => bar * bands / bars;
    /// <summary>Bar height for a band level of 0..1; a low flat stub when off or silent.</summary>
    public static float BarHeight(float level, bool on, float height, float min) =>
        Math.Max(min, (on ? J.Pow(Math.Max(Math.Min(1f, level * 1.12f), 0f), 1.25f) : .03f) * height);
    /// <summary>Bright up to the amount, dim after it.</summary>
    public static float BarAlpha(int bar, int bars, int amount) => .2f + .8f * Math.Clamp(amount / 100f * bars - bar, 0f, 1f);
}
