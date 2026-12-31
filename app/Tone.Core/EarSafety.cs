using System.Globalization;
using System.Text.Json.Nodes;

namespace Tone.Core;

// Weekly sound dose estimate, following RootlessJamesDSP/TarnDSP's EarSafetyManager (GPL-3.0) and the WHO / ITU-T H.870
// adult allowance: 80 dBA for 40 hours a week is 100 %, 3 dB exchange rate, nothing below 60 dBA.

public static class DoseMath
{
    public const double WeekRefSeconds = 40.0 * 3600.0;
    public const float MinDoseDba = 60f;
    /// <summary>Levels below this do not count as listening time.</summary>
    public const float ActiveDba = 30f;

    /// <summary>Share of the weekly allowance (1.0 = all of it) used by the seconds at that level.</summary>
    public static double Fraction(double seconds, float dba) =>
        !float.IsFinite(dba) || dba < MinDoseDba || seconds <= 0 ? 0.0 : seconds / WeekRefSeconds * Math.Pow(10.0, (dba - 80.0) / 10.0);
}

public sealed record DoseSnapshot(float TodayPercent, float WeekPercent, int TodayMinutes, float EstimatedDba = 0f, float ReductionDb = 0f);

/// <summary>Rolling seven days, one entry per epoch day.</summary>
public sealed class DoseLog
{
    private readonly Dictionary<long, double> _dose = [];
    private readonly Dictionary<long, double> _seconds = [];

    public void Add(long day, double dt, float dba)
    {
        Prune(day);
        // long gaps mean the clock jumped or nothing was measured
        if (dt <= 0 || dt > 10 || !float.IsFinite(dba) || dba < DoseMath.ActiveDba) return;
        _seconds[day] = _seconds.GetValueOrDefault(day) + dt;
        var f = DoseMath.Fraction(dt, dba);
        if (f > 0) _dose[day] = _dose.GetValueOrDefault(day) + f;
    }

    private void Prune(long today)
    {
        foreach (var d in new[] { _dose, _seconds })
            foreach (var k in d.Keys.Where(k => k < today - 6 || k > today).ToList()) d.Remove(k);
    }

    public DoseSnapshot Snapshot(long day, float dba = 0f, float reduction = 0f)
    {
        Prune(day);
        return new DoseSnapshot((float)(_dose.GetValueOrDefault(day) * 100), (float)(_dose.Values.Sum() * 100),
            (int)(_seconds.GetValueOrDefault(day) / 60), dba, reduction);
    }

    public string ToJson()
    {
        var o = new JsonObject();
        foreach (var day in _seconds.Keys.Union(_dose.Keys))
            o[day.ToString(CultureInfo.InvariantCulture)] = new JsonObject { ["d"] = _dose.GetValueOrDefault(day), ["s"] = _seconds.GetValueOrDefault(day) };
        return o.ToJsonString();
    }

    public static DoseLog FromJson(string? s)
    {
        try
        {
            var o = Json.Parse(s!);
            var log = new DoseLog();
            foreach (var (k, n) in o)
            {
                var e = n!.AsObject();
                var day = long.Parse(k, CultureInfo.InvariantCulture);
                log._dose[day] = e.OptDouble("d", 0.0); log._seconds[day] = e.OptDouble("s", 0.0);
            }
            return log;
        }
        catch (Exception) { return new DoseLog(); }
    }
}
