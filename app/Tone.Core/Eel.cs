using System.Text.RegularExpressions;

namespace Tone.Core;

// LiveProg (.eel) script metadata. The parameter syntax and parsing follow RootlessJamesDSP's liveprog package
// (Tim Schneeberger, GPL-3.0): "name:default<min,max,step>Label" and "name:default<min,max,step{a,b}>Label",
// with the current value taken from the "name = value;" assignment in the script.

public sealed record EelParam(
    string Key, string Label, float? Default, float Value, float Min, float Max, float Step,
    /// <summary>Names of the values 0, 1, 2... for a choice; empty for a number.</summary>
    EqList<string>? Choices = null)
{
    public EqList<string> Options => Choices ?? EqList<string>.Empty;
    public bool IsInt => Options.Count > 0 || Step == (float)Math.Floor(Step);
    public float Clamp(float v)
    {
        var x = Math.Clamp(v.Fin(Default ?? Value), Min, Max);
        return IsInt ? Math.Clamp((float)J.Round(x), Min, Max) : x;
    }
    public string Format(float v) => IsInt ? J.Round(v).ToString() : J.F(v, 2);
}

public sealed record EelScript(string Description, EqList<EelParam> Params);

public static class EelParser
{
    private const string Num = @"-?\d+\.?\d*";
    private const RegexOptions Ascii = RegexOptions.ECMAScript;
    private static readonly Regex Range = new($@"(\w+):({Num})?<({Num}),({Num}),?({Num})?>([^\n]+)", Ascii);
    private static readonly Regex List = new($@"(\w+):({Num})?<({Num}),({Num}),?({Num})?\{{([^}}]*)\}}>([^\n]*)", Ascii);
    private static readonly Regex Desc = new(@"^desc:([^\r\n]+)", Ascii | RegexOptions.Multiline);

    private static Regex Assignment(string key) => new($@"(?<![\w.]){Regex.Escape(key)}\s*=\s*({Num})\s*;", Ascii);

    public static EelScript Parse(string text)
    {
        var seen = new HashSet<string>();
        var ps = new List<EelParam>();
        foreach (var line in J.Lines(text))
        {
            var p = Number(line, text) ?? Choice(line, text);
            if (p != null && seen.Add(p.Key)) ps.Add(p);
        }
        var d = Desc.Match(text);
        return new EelScript(d.Success ? d.Groups[1].Value.Trim() : "", ps.ToEqList());
    }

    private static float? Current(string key, string text) =>
        Assignment(key).Match(text) is { Success: true } m ? J.FloatOrNull(m.Groups[1].Value) : null;

    private static EelParam? Number(string line, string text)
    {
        var m = Range.Match(line);
        if (!m.Success) return null;
        var g = m.Groups;
        if (J.FloatOrNull(g[3].Value) is not { } min || J.FloatOrNull(g[4].Value) is not { } max) return null;
        if (Current(g[1].Value, text) is not { } cur || min >= max) return null;
        return new EelParam(g[1].Value, g[6].Value.Trim(), J.FloatOrNull(g[2].Value), Math.Clamp(cur, min, max), min, max, J.FloatOrNull(g[5].Value) ?? 0.1f);
    }

    private static EelParam? Choice(string line, string text)
    {
        var m = List.Match(line);
        if (!m.Success) return null;
        var g = m.Groups;
        if (J.FloatOrNull(g[3].Value) is not { } min || J.FloatOrNull(g[4].Value) is not { } max) return null;
        if (Current(g[1].Value, text) is not { } cur || min != 0f || max <= min) return null;
        return new EelParam(g[1].Value, g[7].Value.Trim(), J.FloatOrNull(g[2].Value), Math.Clamp(cur, min, max), min, max, 1f,
            g[6].Value.Split(',').Select(x => x.Trim()).ToEqList());
    }

    /// <summary>The script with each known parameter in values written into its assignment.</summary>
    public static string Apply(string text, IReadOnlyDictionary<string, float> values)
    {
        if (values.Count == 0) return text;
        var o = text;
        foreach (var p in Parse(text).Params)
        {
            if (!values.TryGetValue(p.Key, out var v)) continue;
            var m = Assignment(p.Key).Match(o);
            if (!m.Success) continue;
            var g = m.Groups[1];
            o = string.Concat(o.AsSpan(0, g.Index), p.Format(p.Clamp(v)), o.AsSpan(g.Index + g.Length));
        }
        return o;
    }
}

/// <summary>A bundled script as shown to the user, under Group in the picker. Hidden ones are developer demos.</summary>
public sealed record BuiltinScript(string File, string Name, string Blurb, bool Hidden = false, string Group = "")
{
    public string Id => "builtin:" + File;
}

public static class EelCatalog
{
    private static BuiltinScript Show(string f, string n, string b) => new(f + ".eel", n, b);
    private static BuiltinScript Demo(string f, string n) => new(f + ".eel", n, "Developer example", true);
    private static IEnumerable<BuiltinScript> Grouped(string name, params BuiltinScript[] s) => s.Select(x => x with { Group = name });

    /// <summary>The picker's groups, in the order shown.</summary>
    public static readonly IReadOnlyList<string> Groups = ["Fix", "Space", "Movement", "Colour", "Utility"];

    public static readonly IReadOnlyList<BuiltinScript> All =
    [
        .. Grouped("Fix",
            Show("deesser", "De-esser", "Softens harsh S sounds and cymbals, only while they stick out."),
            Show("stftDenoise", "Noise reduction", "Reduces steady hiss."),
            Show("timeAdjustment", "Channel delay", "Delays left or right to line them up."),
            Show("stereoPhaseInvert", "Polarity", "Inverts the polarity of either channel.")),
        .. Grouped("Space",
            Show("depthsurround", "Depth surround", "Adds depth and width with short cross-delays."),
            Show("stereowide", "Stereo width", "Widens or narrows the stereo image."),
            Show("autoWideness", "Auto width", "Creates width, also for near-mono material."),
            Show("stereoFieldManipulator", "Stereo field", "Adjusts centre, sides and balance separately."),
            Show("msCentreBoost", "Centre and sides", "Separate level for the centre and the sides."),
            Show("stftCentreBoost", "Vocal focus", "Brings the centre of the mix forward."),
            Show("hadamVerb", "Diffuse reverb", "A dense modulated delay reverb."),
            Show("metallic-reverb", "Metallic echo", "A short resonant delay.")),
        .. Grouped("Movement",
            Show("rotate8d", "8D rotation", "Circles the whole mix around your head. Best on headphones."),
            Show("tremolo", "Tremolo and auto-pan", "Pulses the volume or sways the sound from side to side."),
            Show("delayChorus", "Delay and chorus", "Echoes with optional chorus movement."),
            Show("phaseshifter", "Phaser", "A slow sweeping phase effect.")),
        .. Grouped("Colour",
            Show("transient", "Punch", "Sharpens or softens hits, and shortens or lengthens their tails."),
            Show("tape", "Tape", "Warm saturation, a fuller low end, softer highs and a slight waver."),
            Show("vinyl", "Vinyl", "Quiet crackle and rumble, a slight waver and narrower bass."),
            Show("air", "Air", "Adds a little sparkle above the top of the mix."),
            Show("viper_dynamicbass_preset", "Dynamic bass presets", "Level-dependent bass tuned by headphone type."),
            Show("viper_dynamicbass", "Dynamic bass (manual)", "Level-dependent bass with every control."),
            Show("lofiDistortionMangler", "Lo-fi", "Crushed, noisy, degraded sound."),
            Show("pitchDownshift", "Pitch down", "Lowers the pitch of everything.")),
        .. Grouped("Utility",
            Show("bassMono", "Mono bass", "Puts the low bass in the middle and leaves the rest in stereo."),
            Show("stftCentreCut", "Centre remove", "Takes out the centre, often the lead vocal."),
            Show("lowpass", "Low-pass filter", "Keeps only the lows."),
            Show("highpass", "High-pass filter", "Removes the lows."),
            Show("gainControl", "Gain", "A plain level control."),
            Show("swapChannels", "Swap channels", "Exchanges or mixes left and right."),
            Show("downmixer", "Mono", "Mixes both channels to mono.")),
        Demo("3bandSplitting", "3-band splitting"), Demo("8bandSplitting", "8-band splitting"),
        Demo("audioGlitchGenerator", "Glitch generator"), Demo("autopeakfilter", "Peak-following filter"),
        Demo("butterworth3Band", "Butterworth 3 bands"), Demo("butterworth8Band", "Butterworth 8 bands"), Demo("dc_remove", "DC filter"),
        Demo("decimate", "Decimate"), Demo("fftConvolution2x4x2", "FFT convolution"), Demo("fftConvolutionHRTF", "HRTF convolution"),
        Demo("firFilter", "FIR filtering"), Demo("firlsProc", "FIR design"), Demo("fractionalDelayline", "Fractional delay"),
        Demo("polyphaseFilterbank", "Polyphase filterbank"), Demo("polyphaseFilterbankEqualization", "Polyphase equaliser"), Demo("stftFilter", "STFT filter"),
    ];
}
