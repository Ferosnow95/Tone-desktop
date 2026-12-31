namespace Tone.Core;

/// <summary>The tiles of the Pipeline chain, in the order the audio passes through them.</summary>
public static class PipelineStages
{
    public sealed record Stage(string Name, bool On);

    /// <summary>Names too long for a tile.</summary>
    private static readonly Dictionary<string, string> TileNames = new()
    {
        ["builtin:tremolo.eel"] = "Tremolo", ["builtin:viper_dynamicbass_preset.eel"] = "Bass presets", ["builtin:viper_dynamicbass.eel"] = "Bass manual",
    };

    public static string ScriptName(string id)
    {
        var n = EelCatalog.All.FirstOrDefault(x => x.Id == id)?.Name;
        if (n != null) return n;
        var rest = id[(id.IndexOf(':') + 1)..];
        return rest.EndsWith(".eel", StringComparison.Ordinal) ? rest[..^4] : rest;
    }

    private static readonly Dictionary<string, string> Titles = new()
    {
        ["Param EQ"] = "Parametric EQ", ["Hearing"] = "Hearing match", ["Tube"] = "Vacuum tube", ["Compander"] = "Compander",
        ["V. bass"] = "Virtual bass", ["Target"] = "Target and tilt", ["EQ"] = "Equalizer", ["Loud"] = "Loudness", ["Widen"] = "Stereo widening",
        ["Studio"] = "Studio reverb", ["Vol. loud"] = "Adaptive loudness", ["Limit"] = "Limiter", ["Dynamics"] = "Compressor",
        ["Night"] = "Night mode", ["Dyn bass"] = "Dynamic bass", ["Warmth"] = "Analog warmth", ["Virtual"] = "Virtualizer", ["Depth"] = "Depth surround",
    };

    /// <summary>The full name of a stage, for places with more room than a tile.</summary>
    public static string Title(string stage) => Titles.GetValueOrDefault(stage)
        ?? (TileNames.FirstOrDefault(x => x.Value == stage) is { Key: { } id } ? ScriptName(id) : stage);

    private static List<Stage> Scripts(LiveProgConfig c, bool on)
    {
        var running = on ? c.Slots().Values.Select(x => x == LiveProgConfig.DepthId ? "Depth" : TileNames.GetValueOrDefault(x) ?? ScriptName(x)).ToList() : [];
        return running.Count == 0 ? [new Stage("Script", false)] : running.Select(x => new Stage(x, true)).ToList();
    }

    /// <summary>captured: the full engine runs, which alone has the extra effects. on: Tone is enabled.</summary>
    public static List<Stage> Build(Profile p, bool on, bool captured, bool autoEq, DdcData? ddc, bool hearingSaved, bool speaker, bool additive = false)
    {
        var sw = p.Switches; var t = p.Tone; var s = p.Space; var x = p.Fx; var c = p.Capture;
        var tone = on && sw.Tone;
        bool Has(Toggle k) => on && p.IsEffective(k);
        var auto = autoEq && Has(Toggle.Autoeq);
        var ddcOn = ddc != null && Has(Toggle.Ddc);
        var para = on && sw.EqOn && x.Parametric.On && x.Parametric.Bands.Count > 0;
        var target = tone && (t.Target != TargetCurve.Off || t.BassTilt != 0f || t.TrebleTilt != 0f);
        var eq = Has(Toggle.Eq) && (additive || !x.Parametric.On);
        var bass = Has(Toggle.Bass) && t.Bass > 0;
        var balance = tone && t.Balance != 0;
        var comp = Has(Toggle.Comp) && (t.Dynamics > 0 || t.Night);
        var night = Has(Toggle.Comp) && t.Night;
        var dynBass = Has(Toggle.Dynbass) && t.DynBass > 0;
        var warmth = Has(Toggle.Warmth) && t.Warmth > 0;
        var limit = Has(Toggle.Limiter) || night;
        var reverb = Has(Toggle.Reverb) && s.Amount > 0 && s.Controls.Wet > 0f;
        var virt = Has(Toggle.Virtualizer) && s.VirtMode != VirtMode.Off && s.VirtStrength * s.Amount > 0f;
        var loud = Has(Toggle.Loudness) && t.Loudness > 0;
        static Stage St(string n, bool o) => new(n, o);

        if (!captured) return
        [
            St("AutoEQ", auto), St("DDC", ddcOn), St("Target", target), .. x.Parametric.On ? additive ? new[] { St("EQ", eq), St("Param EQ", para) } : [St("Param EQ", para)] : [St("EQ", eq)], St("Bass", bass),
            St("Loud", loud), St("Balance", balance), St("Dynamics", comp), St("Night", night), St("Dyn bass", dynBass),
            St("Warmth", warmth), St("Limit", limit), St("Reverb", reverb), St("Virtual", virt),
        ];
        var nativeDdc = ddc != null && ddc.Text.Length > 0;
        var studio = x.Reverb.UseEngine && on && sw.ReverbOn && s.Amount > 0;
        // gain, then the exact filters, then the engine's own fixed order, then the effects after it
        Stage?[] all =
        [
            St("Balance", balance),
            St("AutoEQ", auto),
            St("Param EQ", para),
            St("Hearing", tone && x.Hearing.On && x.Hearing.Strength > 0 && hearingSaved && !speaker),
            St("Tube", tone && x.Tube.On),
            St("Compander", tone && x.Compander.On),
            St("V. bass", tone && x.VirtualBass.On && x.VirtualBass.Strength > 0),
            !nativeDdc ? St("DDC", ddcOn) : null,
            St("Target", target), St("EQ", eq), St("Bass", bass), St("Loud", loud),
            St("Convolver", on && sw.ConvolverOn && c.ConvolverFile.Length > 0),
            nativeDdc ? St("DDC", ddcOn) : null,
            .. Scripts(x.LiveProg, on),
            St("Crossfeed", on && sw.CrossfeedOn),
            St("Widen", on && sw.WidenOn && c.Widen > 0),
            St("Studio", studio),
            St("Vol. loud", tone && x.Loudness.On && x.Loudness.Strength > 0),
            St("Ear safety", on && x.EarSafety.On && !(speaker && x.EarSafety.SkipSpeaker)),
            St("Limit", limit),
            St("Dynamics", comp), St("Night", night), St("Dyn bass", dynBass), St("Warmth", warmth),
            St("Reverb", reverb && !studio), St("Virtual", virt),
        ];
        return all.OfType<Stage>().ToList();
    }
}
