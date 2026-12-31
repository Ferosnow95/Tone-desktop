using System.Globalization;
using System.Text.Json.Nodes;

namespace Tone.Core;

/// <summary>What an output runs before anything was chosen on Windows: flat, every effect off, the limiter on.</summary>
public static class WindowsStart
{
    public static readonly Profile Profile = new()
    {
        Tone = new ToneConfig { Shape = EqShape.Flat, Base = EqShape.Flat, Gains = EqMath.ShapeGains(EqShape.Flat, 60), Limiter = true },
        Switches = new Switches(Reverb: false, Virtualizer: false, Bass: false, Loudness: false),
    };

    /// <summary>The starting profile with a graphic EQ curve given at any frequencies.</summary>
    public static Profile WithCurve(IReadOnlyList<float> freqs, IReadOnlyList<float> gains)
    {
        var at = EqMath.Freqs.Select(f => J.Round(Math.Clamp(Resample.At(freqs, gains, f), -EqMath.MaxDb, EqMath.MaxDb) * 10) / 10f).ToEqList();
        var shape = at.All(g => g == 0f) ? EqShape.Flat : EqShape.Custom;
        return Profile with { Tone = Profile.Tone with { Shape = shape, Base = EqShape.Flat, Gains = at } };
    }
}

public static class Resample
{
    /// <summary>Linear on a log frequency axis, held flat beyond the ends.</summary>
    public static float At(IReadOnlyList<float> freqs, IReadOnlyList<float> gains, float f)
    {
        var n = Math.Min(freqs.Count, gains.Count);
        if (n == 0) return 0f;
        if (f <= freqs[0]) return gains[0];
        for (var i = 1; i < n; i++)
        {
            if (f > freqs[i]) continue;
            var t = Math.Log(f / freqs[i - 1]) / Math.Log(freqs[i] / freqs[i - 1]);
            return (float)(gains[i - 1] + t * (gains[i] - gains[i - 1]));
        }
        return gains[n - 1];
    }
}

/// <summary>A preset file: the phone app's profile JSON with a name. FxSound .fac files give their EQ curve only.</summary>
public static class PresetFile
{
    public const string Extension = ".tone.json";
    public const int MaxBytes = 1 << 20;

    public static string Write(string name, Profile p)
    {
        var o = new JsonObject { ["name"] = name };
        // the marker only matters with Parametric on; the factory files stay as they are
        foreach (var (k, v) in p.Fx.Parametric.On ? ProfileJson.ToStored(p) : ProfileJson.ToJson(p)) o[k] = v?.DeepClone();
        return o.ToJsonString();
    }

    /// <summary>The name in the file, if any, and the profile; null when the text is not a profile.</summary>
    public static (string? Name, Profile Profile)? Read(string text)
    {
        if (Json.TryParse(text) is not { } o || (o.OptArray("gains") == null && o.OptObject("switches") == null)) return null;
        try
        {
            var name = o["name"] == null ? null : o.OptString("name").Trim();
            return (string.IsNullOrEmpty(name) ? null : name, ProfileJson.FromStored(o));
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or ArgumentException) { return null; }
    }

    public static (string Name, Profile Profile)? FromFac(string text, string fallbackName)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).ToArray();
        if (lines.Length < 3 || !lines[0].Contains("Effect Type")) return null;
        static float? Number(string line) => float.TryParse(line.Split(':')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v) ? v : null;
        var freqs = new List<float>();
        var gains = new List<float>();
        var on = true;
        foreach (var line in lines)
        {
            if (line.EndsWith(": On/Off Flag")) on = Number(line) != 0f;
            else if (line.EndsWith(": CF") && Number(line) is { } f && f > 0) freqs.Add(f);
            else if (line.EndsWith(": Boost/Cut") && Number(line) is { } g) gains.Add(g);
        }
        if (freqs.Count == 0 || freqs.Count != gains.Count) return null;
        var name = lines[2].Length > 0 ? lines[2] : fallbackName;
        return (name, on ? WindowsStart.WithCurve(freqs, gains) : WindowsStart.Profile);
    }

    public static string Clean(string name) => string.Concat(name.Trim().Split(Path.GetInvalidFileNameChars().Concat("<>:\"/\\|?*").ToArray())).Trim('.', ' ');
}

public static class Versions
{
    /// <summary>Whether a release is newer than this copy. Test builds (0.3.0.x) come before the release 0.3.0.</summary>
    public static bool Newer(Version release, Version current, bool testBuild)
    {
        static Version Three(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
        var (a, b) = (Three(release), Three(current));
        if (a != b) return a > b;
        return testBuild ? release.Revision <= 0 : Math.Max(0, release.Revision) > Math.Max(0, current.Revision);
    }
}
