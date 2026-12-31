using System.Text;
using System.Text.RegularExpressions;

namespace Tone.Core;

/// <summary>The 30-band grid every EQ-like layer is evaluated on and summed in dB.</summary>
public static class Grid
{
    public static readonly float[] Centers =
    [
        20f, 25f, 31.5f, 40f, 50f, 63f, 80f, 100f, 125f, 160f, 200f, 250f, 315f, 400f, 500f,
        630f, 800f, 1000f, 1250f, 1600f, 2000f, 2500f, 3150f, 4000f, 5000f, 6300f, 8000f, 10000f, 12500f, 16000f,
    ];
    public const int N = 30;
    /// <summary>Upper band edges: geometric means of neighbours, the last band reaches 20 kHz.</summary>
    public static readonly float[] Edges = Enumerable.Range(0, N).Select(i => i == N - 1 ? 20000f : J.Sqrt(Centers[i] * Centers[i + 1])).ToArray();
    public static float LowerEdge(int i) => i == 0 ? Centers[0] / J.Sqrt(Centers[1] / Centers[0]) : Edges[i - 1];

    /// <summary>Mean of f (dB) over five log-spaced points inside each band.</summary>
    public static float[] BandAverage(Func<float, float> f)
    {
        var r = new float[N];
        for (var i = 0; i < N; i++)
        {
            float lo = LowerEdge(i), hi = Edges[i], s = 0f;
            for (var k = 0; k < 5; k++) s += f(lo * J.Pow(hi / lo, (k + .5f) / 5f));
            r[i] = s / 5f;
        }
        return r;
    }
    public static float[] Zeros() => new float[N];
    public static string Label(int i)
    {
        var c = Centers[i];
        static string Short(float k) => k == (int)k ? ((int)k).ToString() : J.F(k, 1);
        return c >= 1000f ? Short(c / 1000f) + "k" : Short(c);
    }
}

public enum FilterType { Pk, Lsc, Hsc }

public static class FilterTypes
{
    public static string Label(this FilterType t) => t switch { FilterType.Pk => "Peak", FilterType.Lsc => "Low shelf", _ => "High shelf" };
}

public sealed record ParamFilter(FilterType Type, float Fc, float GainDb, float Q, bool Enabled = true);

public static class Biquad
{
    public const double Fs = 48000.0;

    /// <summary>RBJ cookbook coefficients (b0, b1, b2, a1, a2), normalised by a0.</summary>
    public static double[] Coeffs(FilterType type, float fc, float gainDb, float q, double fs = Fs)
    {
        var a = Math.Pow(10.0, gainDb / 40.0);
        var w0 = 2 * Math.PI * Math.Clamp(fc, 1f, (float)(fs / 2.2)) / fs;
        var c = Math.Cos(w0);
        var alpha = Math.Sin(w0) / (2 * Math.Clamp(q, 0.05f, 30f));
        var sa = 2 * Math.Sqrt(a) * alpha;
        double b0, b1, b2, a0, a1, a2;
        switch (type)
        {
            case FilterType.Pk:
                b0 = 1 + alpha * a; b1 = -2 * c; b2 = 1 - alpha * a; a0 = 1 + alpha / a; a1 = -2 * c; a2 = 1 - alpha / a; break;
            case FilterType.Lsc:
                b0 = a * (a + 1 - (a - 1) * c + sa); b1 = 2 * a * (a - 1 - (a + 1) * c); b2 = a * (a + 1 - (a - 1) * c - sa);
                a0 = a + 1 + (a - 1) * c + sa; a1 = -2 * (a - 1 + (a + 1) * c); a2 = a + 1 + (a - 1) * c - sa; break;
            default:
                b0 = a * (a + 1 + (a - 1) * c + sa); b1 = -2 * a * (a - 1 + (a + 1) * c); b2 = a * (a + 1 + (a - 1) * c - sa);
                a0 = a + 1 - (a - 1) * c + sa; a1 = 2 * (a - 1 - (a + 1) * c); a2 = a + 1 - (a - 1) * c - sa; break;
        }
        return [b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0];
    }

    /// <summary>Magnitude in dB of the section at f.</summary>
    public static float MagDb(IReadOnlyList<double> k, float f, double fs = Fs)
    {
        var w = 2 * Math.PI * f / fs;
        double c1 = Math.Cos(w), s1 = Math.Sin(w), c2 = Math.Cos(2 * w), s2 = Math.Sin(2 * w);
        double nr = k[0] + k[1] * c1 + k[2] * c2, ni = -(k[1] * s1 + k[2] * s2);
        double dr = 1 + k[3] * c1 + k[4] * c2, di = -(k[3] * s1 + k[4] * s2);
        double num = nr * nr + ni * ni, den = dr * dr + di * di;
        if (den <= 1e-30 || num <= 1e-30) return num <= 1e-30 ? -120f : 120f;
        // wide limits: a .vdc may carry its whole level as one tiny gain section
        return Math.Clamp((float)(10 * Math.Log10(num / den)), -300f, 300f);
    }

    public static float MagDb(ParamFilter fl, float f) => MagDb(Coeffs(fl.Type, fl.Fc, fl.GainDb, fl.Q), f);

    public static bool Stable(double a1, double a2) => Math.Abs(a2) < 1.0 + 1e-6 && Math.Abs(a1) < 1.0 + a2 + 1e-6;

    /// <summary>Sum of the filters (dB) averaged inside each grid band.</summary>
    public static float[] ToGrid(IEnumerable<ParamFilter> filters)
    {
        var ks = filters.Where(x => x.Enabled && x.GainDb != 0f).Select(x => Coeffs(x.Type, x.Fc, x.GainDb, x.Q)).ToArray();
        if (ks.Length == 0) return Grid.Zeros();
        return Grid.BandAverage(f => { var s = 0f; foreach (var k in ks) s += MagDb(k, f); return s; });
    }
}

public sealed record AutoEqProfile(
    string Name, string Source, string Path, float PreampDb, EqList<ParamFilter> Filters,
    /// <summary>Set once the user has changed anything after the import.</summary>
    bool Edited = false)
{
    public string Label => Edited ? $"{Name} (edited)" : Name;
    public AutoEqProfile WithFilters(IEnumerable<ParamFilter> f, float? pre = null) => this with { Filters = f.ToEqList(), PreampDb = pre ?? PreampDb, Edited = true };
}

public sealed record AutoEqEntry(string Name, string RawPath, string Source, string Form, string Detail)
{
    public string Path => Pct.Decode(RawPath);
    public string Label => Name;
    public string Sub => string.Join(" · ", new[] { Source, string.IsNullOrWhiteSpace(Detail) ? Form : Detail }.Where(x => !string.IsNullOrWhiteSpace(x)));
}

public static class Pct
{
    public static string Decode(string s)
    {
        var o = new MemoryStream();
        var i = 0;
        while (i < s.Length)
        {
            var ch = s[i];
            if (ch == '%' && i + 2 < s.Length && int.TryParse(s.AsSpan(i + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out var hex))
            {
                o.WriteByte((byte)hex); i += 3; continue;
            }
            // one UTF-16 unit at a time, as the phone does: half a surrogate pair becomes "?"
            o.Write(char.IsSurrogate(ch) ? "?"u8 : Encoding.UTF8.GetBytes(ch.ToString())); i++;
        }
        return Encoding.UTF8.GetString(o.ToArray());
    }
    public static string Encode(string s)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            var c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || "-_.~()".Contains(c)) sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }
}

public static class AutoEqParser
{
    private const RegexOptions Ascii = RegexOptions.ECMAScript | RegexOptions.IgnoreCase;
    private static readonly Regex Preamp = new(@"Preamp\s*:\s*(-?[\d.]+)\s*dB", Ascii);
    private static readonly Regex Filter = new(
        @"Filter\s*\d*\s*:\s*(ON|OFF)\s+([A-Za-z]+)\s+Fc\s+(-?[\d.]+)\s*Hz(?:\s+Gain\s+(-?[\d.]+)\s*dB)?(?:\s+Q\s+(-?[\d.]+))?", Ascii);
    private static FilterType? Type(string s) => s.ToUpperInvariant() switch
    {
        "PK" or "PEQ" or "PEAK" => FilterType.Pk,
        "LSC" or "LS" or "LSQ" => FilterType.Lsc,
        "HSC" or "HS" or "HSQ" => FilterType.Hsc,
        _ => null,
    };

    /// <summary>Parses an AutoEq ParametricEQ.txt. Null when no filter was found.</summary>
    public static (float Preamp, EqList<ParamFilter> Filters)? Parse(string text)
    {
        var p = Preamp.Match(text);
        var pre = p.Success ? J.FloatOrNull(p.Groups[1].Value) ?? 0f : 0f;
        var filters = new List<ParamFilter>();
        foreach (Match m in Filter.Matches(text))
        {
            if (Type(m.Groups[2].Value) is not { } t || J.FloatOrNull(m.Groups[3].Value) is not { } fc) continue;
            var g = J.FloatOrNull(m.Groups[4].Value) ?? 0f;
            var q = J.FloatOrNull(m.Groups[5].Value) ?? (t == FilterType.Pk ? 1f : 0.707f);
            filters.Add(new ParamFilter(t, fc, g, q, m.Groups[1].Value.Equals("ON", StringComparison.OrdinalIgnoreCase)));
        }
        return filters.Count == 0 ? null : (pre, filters.ToEqList());
    }

    private static readonly Regex Line = new(@"^- \[([^\r\n]+?)\]\(\./([^\r\n]+?)\) by ([^\r\n]+)\z");

    /// <summary>Parses results/INDEX.md of the AutoEq repository.</summary>
    public static List<AutoEqEntry> ParseIndex(string md)
    {
        var r = new List<AutoEqEntry>();
        foreach (var line in J.Lines(md))
        {
            var m = Line.Match(line.Trim());
            if (!m.Success) continue;
            var raw = m.Groups[2].Value;
            var parts = raw.Split('/');
            if (parts.Length < 3) continue;
            var by = m.Groups[3].Value;
            var on = by.IndexOf(" on ", StringComparison.Ordinal);
            var source = (on < 0 ? by : by[..on]).Trim();
            var detail = on < 0 ? "" : by[(on + 4)..].Trim();
            r.Add(new AutoEqEntry(m.Groups[1].Value, raw, source, Pct.Decode(parts[1]), detail));
        }
        return r;
    }

    public static string[] Words(string q) => q.ToLowerInvariant().Split([' ', '\t', '\n', '\r', '\f', '\v'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Every query word must appear in the name or source, shorter names first.</summary>
    public static List<AutoEqEntry> Search(IReadOnlyList<AutoEqEntry> all, string query, int limit = int.MaxValue)
    {
        var words = Words(query);
        if (words.Length == 0) return all.Take(limit).ToList();
        return all.Where(e => { var hay = (e.Name + " " + e.Source + " " + e.Form).ToLowerInvariant(); return words.All(w => hay.Contains(w, StringComparison.Ordinal)); })
            .OrderBy(e => e.Name.Length).Take(limit).ToList();
    }

    private const string Base = "https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/";
    public const string IndexUrl = Base + "INDEX.md";
    public static string ProfileUrl(AutoEqEntry e) => Base + e.RawPath + "/" + Pct.Encode(Pct.Decode(e.RawPath[(e.RawPath.LastIndexOf('/') + 1)..]) + " ParametricEQ.txt");
}

/// <summary>
/// Tonal targets, small parametric approximations of the published shapes. AutoEq profiles are fitted to a Harman
/// target, so with a profile active a target contributes only its difference to Harman.
/// </summary>
public enum TargetCurve { Off, Neutral, Harman, HarmanBass }

public static class TargetCurves
{
    public static readonly EqList<ParamFilter> HarmanFilters =
    [
        new(FilterType.Lsc, 105f, 4.5f, 0.7f), new(FilterType.Pk, 3000f, 1.5f, 1.0f), new(FilterType.Hsc, 9000f, -2.5f, 0.7f),
    ];
    public static string Label(this TargetCurve t) => t == TargetCurve.HarmanBass ? "Harman + bass" : t.ToString();
    public static IEnumerable<ParamFilter> Filters(this TargetCurve t) => t switch
    {
        TargetCurve.Harman => HarmanFilters,
        TargetCurve.HarmanBass => HarmanFilters.Append(new ParamFilter(FilterType.Lsc, 85f, 3f, 0.7f)),
        _ => [],
    };
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<TargetCurve, float[]> Cache = new();
    public static float[] Curve(TargetCurve t) => Cache.GetOrAdd(t, x => Biquad.ToGrid(x.Filters()));
}

public static class Layers
{
    public const float TiltMax = 6f;
    public const int BassFreqMin = 40, BassFreqMax = 250, BassFreqDefault = 120;

    /// <summary>The ten user points on the grid as a Catmull-Rom spline over octave index; flat outside 32 Hz to 16 kHz.</summary>
    public static float[] UserCurve(IReadOnlyList<float> g)
    {
        var r = new float[Grid.N];
        for (var n = 0; n < Grid.N; n++)
        {
            var t = Math.Clamp(J.Log2(Grid.Centers[n] / EqMath.Freqs[0]), 0f, 9f);
            var i = Math.Min((int)t, 8);
            var u = t - i;
            float p0 = g[Math.Max(i - 1, 0)], p1 = g[i], p2 = g[i + 1], p3 = g[Math.Min(i + 2, 9)];
            r[n] = 0.5f * (2 * p1 + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u * u + (-p0 + 3 * p1 - 3 * p2 + p3) * u * u * u);
        }
        return r;
    }

    public static float[] BassShelf(float boostDb, int freq) => Grid.Centers.Select(c => EqMath.ShelfDb(c, boostDb, freq)).ToArray();

    /// <summary>Bass tilt is a low shelf around 250 Hz, treble tilt a high shelf around 4 kHz (first order).</summary>
    public static float[] Tilt(float bassTiltDb, float trebleTiltDb) => Grid.Centers.Select(f =>
    {
        var x = f / 4000f;
        var tr = x * x / (1f + x * x);
        return EqMath.ShelfDb(f, bassTiltDb, 250f) + trebleTiltDb * tr;
    }).ToArray();

    public static float[] Target(TargetCurve t, bool withAutoEq)
    {
        if (t == TargetCurve.Off) return Grid.Zeros();
        var c = TargetCurves.Curve(t);
        if (!withAutoEq) return (float[])c.Clone();
        var h = TargetCurves.Curve(TargetCurve.Harman);
        return c.Select((x, i) => x - h[i]).ToArray();
    }

    /// <summary>Low-mid lift and a slight high-shelf rolloff.</summary>
    public static ParamFilter[] Warmth(float amount) => amount <= 0f ? [] :
    [
        new(FilterType.Pk, 250f, 2.5f * amount, 0.8f), new(FilterType.Lsc, 90f, 1.0f * amount, 0.7f), new(FilterType.Hsc, 8000f, -2.5f * amount, 0.7f),
    ];

    public static void Add(float[] a, float[]? b) { if (b != null) for (var i = 0; i < a.Length; i++) a[i] += b[i]; }
}

/// <summary>Per-layer curves on the grid and their sum.</summary>
public sealed record EqBreakdown(
    float[] User, float[] Bass, float[] AutoEq, float[] Target, float[] Tilt, float[] Ddc,
    float[] Sum, float[] Clamped, float AutoPreampDb, float DdcPreampDb, float PreampDb, float[] Parametric);

public static class EqLayers
{
    public const float MinDb = -24f, MaxDb = 15f;

    public static EqBreakdown Compute(Profile p, AutoEqProfile? auto, DeviceCaps? caps = null, DdcData? ddcOverride = null,
        bool additive = false)
    {
        var sw = p.Switches; var t = p.Tone;
        // on the phone parametric mode takes the place of the ten sliders; Windows asks for the two to add up
        var user = sw.EqOn && (additive || !p.Fx.Parametric.On) ? Layers.UserCurve(t.Gains) : Grid.Zeros();
        var bass = sw.BassOn ? Layers.BassShelf(EqMath.BassDb(t.Bass), t.BassFreq) : Grid.Zeros();
        var a = sw.AutoEqOn ? auto : null;
        var autoC = a != null ? Biquad.ToGrid(a.Filters) : Grid.Zeros();
        var target = sw.Tone ? Layers.Target(t.Target, a != null) : Grid.Zeros();
        var tilt = sw.Tone ? Layers.Tilt(t.BassTilt, t.TrebleTilt) : Grid.Zeros();
        var d = ddcOverride ?? t.Ddc;
        var ddc = d != null && sw.DdcOn && d.Gains.Count == Grid.N ? d : null;
        var ddcC = ddc != null ? ddc.Gains.ToArray() : Grid.Zeros();
        var para = sw.EqOn && p.Fx.Parametric.On ? Core.Parametric.ToGrid(p.Fx.Parametric) : Grid.Zeros();
        return Finish(user, bass, autoC, target, tilt, ddcC, a?.PreampDb ?? 0f, ddc?.PreampDb ?? 0f, t.Limiter || (sw.CompOn && t.Night), caps, para);
    }

    public static EqBreakdown Finish(float[] user, float[] bass, float[] auto, float[] target, float[] tilt, float[] ddc,
        float autoPre, float ddcPre, bool limiter, DeviceCaps? caps = null, float[]? parametric = null)
    {
        caps ??= DeviceCaps.Current();
        parametric ??= Grid.Zeros();
        var sum = new float[Grid.N];
        foreach (var l in new[] { user, bass, auto, target, tilt, ddc, parametric }) Layers.Add(sum, l);
        float lo = Math.Max(MinDb, caps.DpMinDb), hi = Math.Min(MaxDb, caps.DpMaxDb);
        var clamped = sum.Select(x => Math.Clamp(x, lo, hi)).ToArray();
        // the AutoEq and DDC preamps already make room for their own boosts; only what is left over needs a cut when no limiter runs
        var net = Math.Max(0f, clamped.Max() + autoPre + ddcPre);
        var pre = autoPre + ddcPre + (limiter ? 0f : -0.5f * net);
        return new EqBreakdown(user, bass, auto, target, tilt, ddc, sum, clamped, autoPre, ddcPre, pre, parametric);
    }
}

/// <summary>An imported ViPER DDC reduced to the band grid; Text is kept when the engine can run the file itself.</summary>
public sealed record DdcData(string Name, int SampleRate, int Sections, EqList<float> Gains, string Text = "")
{
    /// <summary>Cut equal to the highest boost so the correction never clips.</summary>
    public float PreampDb => -Math.Max(0f, Gains.Count > 0 ? Gains.Max() : 0f);
}

/// <summary>
/// .vdc files hold lines "SR_44100:c,c,..." and "SR_48000:..." with five coefficients per biquad section. Real files use the
/// feedback form (denominator 1 - a1 z^-1 - a2 z^-2); the other sign reading is used only when it alone is stable.
/// </summary>
public static class DdcParser
{
    private const int MaxNativeText = 100_000;
    private static readonly Regex Sr = new(@"^\s*SR_(\d+)\s*:\s*([^\r\n]+)\z", RegexOptions.ECMAScript | RegexOptions.IgnoreCase);

    public static DdcData? Parse(string name, string text)
    {
        var sets = new Dictionary<int, double[]>();
        var order = new List<int>();
        foreach (var line in J.Lines(text))
        {
            var m = Sr.Match(line.Trim());
            if (!m.Success || J.IntOrNull(m.Groups[1].Value) is not { } rate) continue;
            var v = m.Groups[2].Value.Split(',', ' ', '\t', ';').Select(x => J.DoubleOrNull(x.Trim())).Where(x => x != null).Select(x => x!.Value).ToArray();
            if (v.Length < 5) continue;
            if (!sets.ContainsKey(rate)) order.Add(rate);
            sets[rate] = v;
        }
        if (sets.Count == 0) return null;
        var sr = sets.ContainsKey(48000) ? 48000 : sets.ContainsKey(44100) ? 44100 : order[0];
        var c = sets[sr];
        var n = c.Length / 5;
        var secs = Enumerable.Range(0, n).Select(i => c.AsSpan(i * 5, 5).ToArray()).ToArray();
        var stdOk = secs.All(s => Biquad.Stable(s[3], s[4]));
        var negOk = secs.All(s => Biquad.Stable(-s[3], -s[4]));
        if (!stdOk && !negOk) return null;
        var negate = negOk;
        var ks = secs.Select(s => negate ? [s[0], s[1], s[2], -s[3], -s[4]] : s).ToArray();
        var gains = Grid.BandAverage(f => { var t = 0f; foreach (var k in ks) t += Biquad.MagDb(k, f, sr); return t; });
        // deep stop bands are fine; a huge boost means the file is not what it seems
        if (gains.Any(g => float.IsNaN(g) || g > 60f)) return null;
        // the native parser needs both rates and reads the feedback form only
        var native = negate && sets.ContainsKey(44100) && sets.ContainsKey(48000) && text.Length <= MaxNativeText;
        return new DdcData(name, sr, n, gains.Select(g => (int)(Math.Max(g, -60f) * 10) / 10f).ToEqList(), native ? text : "");
    }
}

public sealed record MbcBandPlan(
    bool Enabled, float CutoffHz, float AttackMs, float ReleaseMs, float Ratio, float ThresholdDb,
    float KneeDb, float NoiseGateDb, float ExpanderRatio, float PreGainDb, float PostGainDb)
{
    public static MbcBandPlan Off(float cutoff) => new(false, cutoff, 20f, 200f, 1f, 0f, 0f, -90f, 1f, 0f, 0f);
}

public sealed record MbcPlan(bool On, EqList<MbcBandPlan> Bands)
{
    public static readonly MbcPlan Off = new(false, MbcMath.Cutoffs.Select(MbcBandPlan.Off).ToEqList());
}

public sealed record LimiterCfg(float AttackMs, float ReleaseMs, float Ratio, float ThresholdDb, float PostGainDb)
{
    public static readonly LimiterCfg Default = new(Limiter.Attack, Limiter.Release, Limiter.Ratio, Limiter.Threshold, Limiter.PostGain);
    public static readonly LimiterCfg Night = new(1f, 60f, 20f, -3f, 0f);
}

public static class Limiter
{
    public const float Attack = 3f, Release = 80f, Ratio = 12f, Threshold = -2f, PostGain = 0f;
}

public static class MbcMath
{
    /// <summary>Upper band edges: low (bass), low-mid, high-mid, high.</summary>
    public static readonly float[] Cutoffs = [140f, 1000f, 5000f, 20000f];
    public const float MaxDynBassDb = 10f;

    public static float StaticGainDb(float inDb, float preDb, float thr, float ratio, float postDb)
    {
        var x = inDb + preDb;
        var y = x <= thr ? x : thr + (x - thr) / ratio;
        return y - inDb + postDb;
    }

    /// <summary>The low band is lifted before a 3:1 compressor whose threshold compresses the lift away again at -6 dBFS.</summary>
    public static MbcBandPlan DynBass(float boostDb)
    {
        var b = Math.Clamp(boostDb, 0f, MaxDynBassDb);
        return new MbcBandPlan(true, Cutoffs[0], 20f, 250f, 3f, -(b + 12f) / 2f, 4f, -90f, 1f, b, 0f);
    }

    private static float Makeup(float thr, float ratio, float factor) => Math.Clamp(factor * (-6f - thr) * (1f - 1f / ratio), 0f, 18f);

    public static MbcBandPlan Comp(int band, float a)
    {
        float thr = -18f - 14f * a, ratio = 1.5f + 2.5f * a;
        var (atk, rel) = band switch { 0 => (30f, 300f), 1 => (15f, 220f), 2 => (10f, 160f), _ => (5f, 120f) };
        return new MbcBandPlan(true, Cutoffs[band], atk, rel, ratio, thr, 6f, -90f, 1f, 0f, Makeup(thr, ratio, .5f));
    }

    public static MbcBandPlan Night(int band)
    {
        float thr = -36f, ratio = band == 0 ? 4f : 5f;
        var (atk, rel) = band switch { 0 => (25f, 300f), 1 => (10f, 240f), 2 => (6f, 180f), _ => (3f, 120f) };
        return new MbcBandPlan(true, Cutoffs[band], atk, rel, ratio, thr, 10f, -75f, 2f, 0f, Makeup(thr, ratio, .5f));
    }

    public static MbcBandPlan Soft(int band, float w)
    {
        float thr = -24f, ratio = 1.2f + .6f * w;
        return new MbcBandPlan(true, Cutoffs[band], 25f, 300f, ratio, thr, 12f, -90f, 1f, 0f, Makeup(thr, ratio, .3f));
    }

    /// <summary>Per band: Night over the compressor over warmth. Dynamic bass owns the low band unless a compressor is active there.</summary>
    public static MbcPlan Build(float dynBassDb, float compAmount, bool night, float warmth)
    {
        var bands = Enumerable.Range(0, Cutoffs.Length).Select(i =>
        {
            var b = night ? Night(i) : compAmount > 0f ? Comp(i, Math.Clamp(compAmount, 0f, 1f)) : null;
            if (i == 0 && dynBassDb > 0f) return b != null ? b with { PostGainDb = b.PostGainDb + dynBassDb * .5f } : DynBass(dynBassDb);
            if (b != null) return b;
            return i is 1 or 2 && warmth > 0f ? Soft(i, warmth) : MbcBandPlan.Off(Cutoffs[i]);
        }).ToEqList();
        return new MbcPlan(bands.Any(x => x.Enabled), bands);
    }
}

public static class Balance
{
    public const float FloorDb = -60f;
    /// <summary>Balance -100..100 as input gains (left, right): the far channel is attenuated.</summary>
    public static float[] Gains(int balance)
    {
        var b = Math.Clamp(balance, -100, 100) / 100f;
        static float Att(float x) => x <= 0f ? 0f : x >= 1f ? FloorDb : Math.Max(20f * J.Log10(1f - x), FloorDb);
        return [Att(b), Att(-b)];
    }
}

/// <summary>One-tap presets made of the existing effects.</summary>
public sealed record EffectStyle(string Id, string Label, string Blurb, Func<Profile, Profile> Apply)
{
    public static readonly IReadOnlyList<EffectStyle> All =
    [
        new("depth", "Wide stage", "Wide, deep virtual stage", p => p with
        {
            Space = new SpaceConfig(RoomPreset.Studio, RoomPreset.Studio.Controls() with { Size = .55f, Decay = .35f, Wet = .28f, Damping = .55f }, VirtMode.Auto, 1.0f, 72, null),
            Tone = p.Tone with { TrebleTilt = 0.5f, BassTilt = 0f },
            Switches = p.Switches with { Space = true, Reverb = true, Virtualizer = true },
        }),
        new("club", "Club", "Tight, punchy low end", p => p with
        {
            Space = new SpaceConfig(RoomPreset.SmallRoom, RoomPreset.SmallRoom.Controls() with { Size = .25f, Decay = .22f, Wet = .30f, Damping = .6f }, VirtMode.Auto, .45f, 45, null),
            Tone = p.Tone with { Bass = 65, BassFreq = 80, DynBass = 55, Loudness = 40, Limiter = true, BassTilt = 1f, TrebleTilt = 0f },
            Switches = p.Switches with { Space = true, Reverb = true, Virtualizer = true, Tone = true, Bass = true, DynBass = true, Loudness = true },
        }),
        new("live", "Live stage", "Big room, bright and open", p => p with
        {
            Space = new SpaceConfig(RoomPreset.LargeHall, RoomPreset.LargeHall.Controls() with { Size = .85f, Decay = .62f, Wet = .62f, PreDelay = .45f, Damping = .35f }, VirtMode.Auto, .9f, 75, null),
            Tone = p.Tone with { Bass = 40, BassFreq = 110, TrebleTilt = 1.5f, BassTilt = 0f, Warmth = 0 },
            Switches = p.Switches with { Space = true, Reverb = true, Virtualizer = true },
        }),
        new("intimate", "Intimate", "Close, warm, small room", p => p with
        {
            Space = new SpaceConfig(RoomPreset.SmallRoom, RoomPreset.SmallRoom.Controls() with { Size = .2f, Decay = .25f, Wet = .32f, Damping = .8f }, VirtMode.Auto, .3f, 35, null),
            Tone = p.Tone with { Bass = 30, BassFreq = 140, Warmth = 50, BassTilt = 1f, TrebleTilt = -0.5f },
            Switches = p.Switches with { Space = true, Reverb = true, Virtualizer = true, Tone = true, Warmth = true },
        }),
    ];
}
