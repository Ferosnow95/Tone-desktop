using System.Text.Json.Nodes;

namespace Tone.Core;

// Hearing match: a listening preference aid. It is NOT a medical test, not an audiogram and not a hearing aid.
// Levels are relative to digital full scale and depend on the headphones and the volume setting.

public sealed record HearingResult(EqList<float> Left, EqList<float> Right, string DeviceName = "");

public static class Hearing
{
    public const string Disclaimer = "This is not a medical test. It only matches the sound to what you hear best on these headphones at this volume.";
    /// <summary>The five frequencies of the engine's hearing match.</summary>
    public static readonly float[] Freqs = [250f, 1000f, 2000f, 4000f, 8000f];
    public const float MinDb = -72f;
    /// <summary>Loudest tone ever generated, dB below full scale.</summary>
    public const float MaxDb = -18f;
    public const float MaxOffsetDb = 8f;
    private const float MatchQ = 1.1f;

    /// <summary>Peak filters per ear as b0, b1, b2, a1, a2 lists.</summary>
    public static (List<double[]> Left, List<double[]> Right) Filters(HearingResult r, float strength, double fs = Biquad.Fs)
    {
        var s = Math.Clamp(strength.Fin(0f), 0f, 1f);
        List<double[]> Ear(IReadOnlyList<float> g)
        {
            var o = new List<double[]>();
            for (var i = 0; i < Freqs.Length; i++)
            {
                var db = Math.Clamp((i < g.Count ? g[i] : 0f).Fin(0f), 0f, MaxOffsetDb) * s;
                if (!(db < 0.05f)) o.Add(Biquad.Coeffs(FilterType.Pk, Freqs[i], db, MatchQ, fs));
            }
            return o;
        }
        var l = Ear(r.Left); var rr = Ear(r.Right);
        if (l.Count == 0 && rr.Count == 0) return (l, rr);
        // neighbouring peaks add up, so the common cut is taken from the summed response: nothing ever gets louder
        var peak = 0f;
        var f = 20f;
        while (f < 20000f)
        {
            foreach (var k in new[] { l, rr }) peak = Math.Max(peak, k.Aggregate(0f, (a, c) => a + Biquad.MagDb(c, f, fs)));
            f *= 1.03f;
        }
        var gain = Math.Pow(10.0, -peak / 20.0);
        double[] cut = [gain, 0.0, 0.0, 0.0, 0.0];
        return ([cut, .. l], [cut, .. rr]);
    }

    /// <summary>Boost per band for each ear relative to the best threshold of both, 0..8 dB; an untested band gets none.</summary>
    public static (EqList<float> Left, EqList<float> Right) Offsets(IReadOnlyList<float?> left, IReadOnlyList<float?> right)
    {
        var reference = left.Concat(right).Where(x => x != null).Min() ?? MinDb;
        EqList<float> F(IReadOnlyList<float?> l) => Enumerable.Range(0, Freqs.Length)
            .Select(i => i < l.Count && l[i] is { } v ? Math.Clamp(v - reference, 0f, MaxOffsetDb) : 0f).ToEqList();
        return (F(left), F(right));
    }
}

/// <summary>
/// Ten tones (five per ear, left first) with a shortened Hughson-Westlake staircase: climb 6 dB until first heard,
/// then down 6 after "heard" and up 3 after "not heard". A level heard twice while climbing is the threshold.
/// </summary>
public sealed class HearingStaircase
{
    private const int MaxAnswers = 30;
    public int Index { get; private set; }
    public int Total => Hearing.Freqs.Length * 2;
    public float LevelDb { get; private set; } = Hearing.MinDb;
    public bool Done => Index >= Total;
    public bool RightEar => Index >= Hearing.Freqs.Length;
    public float Freq => Hearing.Freqs[Index % Hearing.Freqs.Length];

    private readonly float?[] _thresholds = new float?[Hearing.Freqs.Length * 2];
    private readonly Dictionary<float, int> _heardAt = [];
    private bool _found;
    private bool _climbing = true;
    private int _answers;

    public void Answer(bool heard)
    {
        if (Done) return;
        _answers++;
        if (heard)
        {
            if (_climbing && _found)
            {
                var n = _heardAt.GetValueOrDefault(LevelDb) + 1;
                _heardAt[LevelDb] = n;
                if (n >= 2) { Finish(LevelDb); return; }
            }
            if (LevelDb <= Hearing.MinDb) { Finish(LevelDb); return; }
            _found = true; _climbing = false;
            LevelDb = Math.Max(LevelDb - 6f, Hearing.MinDb);
        }
        else
        {
            if (LevelDb >= Hearing.MaxDb) { Finish(Hearing.MaxDb); return; }
            _climbing = true;
            LevelDb = Math.Min(LevelDb + (_found ? 3f : 6f), Hearing.MaxDb);
        }
        if (_answers >= MaxAnswers) Finish(_heardAt.Count > 0 ? _heardAt.Keys.Min() : LevelDb);
    }

    /// <summary>Leaves this tone untested.</summary>
    public void Skip() { if (!Done) Finish(null); }

    private void Finish(float? db)
    {
        _thresholds[Index] = db;
        Index++;
        LevelDb = Hearing.MinDb; _heardAt.Clear(); _found = false; _climbing = true; _answers = 0;
    }

    public HearingResult Result()
    {
        var n = Hearing.Freqs.Length;
        var (l, r) = Hearing.Offsets(_thresholds[..n], _thresholds[n..]);
        return new HearingResult(l, r);
    }
}

/// <summary>
/// Pulsed pure tone in one ear (400 ms on, 300 ms off, 20 ms raised-cosine ramps), interleaved stereo float. The amplitude
/// is capped at <see cref="Hearing.MaxDb"/> whatever is asked for, and level changes are smoothed.
/// </summary>
public sealed class HearingTone(int rate = 48000)
{
    public volatile float Freq = 1000f;
    public volatile float LevelDb = Hearing.MinDb;
    public volatile bool RightEar;

    private double _phase;
    private int _pos;
    private double _amp;
    private readonly int _on = rate * 4 / 10, _cycle = rate * 7 / 10, _fade = rate / 50;

    public void Fill(float[] o, int frames)
    {
        var max = Math.Pow(10.0, Hearing.MaxDb / 20.0);
        var target = Math.Pow(10.0, Math.Clamp(LevelDb.Fin(Hearing.MinDb), Hearing.MinDb, Hearing.MaxDb) / 20.0);
        var step = 2 * Math.PI * Freq / rate;
        var right = RightEar;
        for (var i = 0; i < frames; i++)
        {
            var env = _pos < _fade ? 0.5 * (1 - Math.Cos(Math.PI * _pos / _fade))
                : _pos < _on - _fade ? 1.0
                : _pos < _on ? 0.5 * (1 - Math.Cos(Math.PI * (_on - _pos) / _fade))
                : 0.0;
            _amp += (target - _amp) * 0.002;
            var s = (float)(Math.Sin(_phase) * Math.Clamp(_amp * env, 0.0, max));
            o[2 * i] = right ? 0f : s;
            o[2 * i + 1] = right ? s : 0f;
            _phase += step;
            if (_phase >= 2 * Math.PI) _phase -= 2 * Math.PI;
            if (++_pos >= _cycle) _pos = 0;
        }
    }
}

/// <summary>Results per output device key.</summary>
public static class HearingStore
{
    public static string ToJson(IReadOnlyDictionary<string, HearingResult> m)
    {
        var o = new JsonObject();
        foreach (var (k, r) in m) o[k] = new JsonObject { ["device"] = r.DeviceName, ["l"] = Json.Array(r.Left), ["r"] = Json.Array(r.Right) };
        return o.ToJsonString();
    }

    public static EqMap<string, HearingResult> FromJson(string? s)
    {
        try
        {
            static EqList<float> L(JsonArray a) => Enumerable.Range(0, Hearing.Freqs.Length)
                .Select(i => Math.Clamp(((float)(i < a.Count ? Json.AsDouble(a[i]) ?? 0.0 : 0.0)).Fin(0f), 0f, Hearing.MaxOffsetDb)).ToEqList();
            var o = Json.Parse(s!);
            return new(o.Select(p =>
            {
                var e = p.Value!.AsObject();
                return new KeyValuePair<string, HearingResult>(p.Key, new HearingResult(L(e["l"]!.AsArray()), L(e["r"]!.AsArray()), e.OptString("device")));
            }).ToList());
        }
        catch (Exception) { return EqMap<string, HearingResult>.Empty; }
    }
}
