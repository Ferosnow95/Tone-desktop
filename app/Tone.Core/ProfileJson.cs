using System.Text.Json.Nodes;

namespace Tone.Core;

/// <summary>The saved form of a profile; the same keys and fallbacks as the phone app.</summary>
public static class ProfileJson
{
    private static JsonNode D(float f) => JsonValue.Create((double)f);

    public static JsonObject Controls(ReverbControls c) => new()
    {
        ["size"] = D(c.Size), ["decay"] = D(c.Decay), ["wet"] = D(c.Wet), ["pre"] = D(c.PreDelay), ["damp"] = D(c.Damping), ["dens"] = D(c.Density),
    };
    public static ReverbControls Controls(JsonObject o) => new(o.OptFloat("size", .5), o.OptFloat("decay", .5), o.OptFloat("wet", .5),
        o.OptFloat("pre", .2), o.OptFloat("damp", .4), o.OptFloat("dens", .8));

    public static JsonObject ToJson(Profile p)
    {
        var s = p.Space; var t = p.Tone; var w = p.Switches; var c = p.Capture;
        var o = new JsonObject
        {
            ["room"] = J.Name(s.Room), ["controls"] = Controls(s.Controls), ["virtMode2"] = J.Name(s.VirtMode),
            ["virtStrength"] = D(s.VirtStrength), ["amount"] = s.Amount, ["preset"] = s.PresetId,
            ["shape"] = J.Name(t.Shape), ["base"] = J.Name(t.Base), ["depth"] = t.Depth, ["gains"] = Json.Array(t.Gains),
            ["bass"] = t.Bass, ["loudness"] = t.Loudness, ["limiter"] = t.Limiter,
            ["bassFreq"] = t.BassFreq, ["target"] = J.Name(t.Target), ["bassTilt"] = D(t.BassTilt), ["trebleTilt"] = D(t.TrebleTilt),
            ["balance"] = t.Balance, ["warmth"] = t.Warmth, ["dynBass"] = t.DynBass, ["dynamics"] = t.Dynamics, ["night"] = t.Night,
            ["ddc"] = t.Ddc is { } d ? Ddc(d) : null,
            ["style"] = p.Style,
            ["fx"] = FxJson.ToJson(p.Fx),
            ["switches"] = new JsonObject
            {
                ["space"] = w.Space, ["tone"] = w.Tone, ["reverb"] = w.Reverb, ["virtualizer"] = w.Virtualizer, ["eq"] = w.Eq, ["bass"] = w.Bass, ["loudness"] = w.Loudness,
                ["autoeq"] = w.Autoeq, ["ddc"] = w.Ddc, ["comp"] = w.Comp, ["dynBass"] = w.DynBass, ["warmth"] = w.Warmth,
                ["crossfeed"] = w.Crossfeed, ["widen"] = w.Widen, ["convolver"] = w.Convolver,
            },
            ["capture"] = new JsonObject
            {
                ["crossfeedMode"] = c.CrossfeedMode, ["widen"] = c.Widen, ["convolverFile"] = c.ConvolverFile, ["trimDb"] = D(c.TrimDb), ["trimOn"] = c.TrimOn,
            },
        };
        if (t.Drawn != null)
        {
            o["drawn"] = Json.Array(t.Drawn);
            o["drawnDepth"] = t.DrawnDepth;
        }
        return o;
    }

    /// <summary>Marks a profile saved since the curve and the parametric bands add up.</summary>
    public const string Additive = "curveAndParametric";

    public static JsonObject ToStored(Profile p)
    {
        var o = ToJson(p);
        o[Additive] = true;
        return o;
    }

    /// <summary>
    /// A stored or imported profile. Without the marker, one with Parametric on was heard without its curve, so the
    /// curve becomes flat (Base and Depth stay) and it sounds as before.
    /// </summary>
    public static Profile FromStored(JsonObject o)
    {
        var p = FromJson(o);
        if (o.OptBoolean(Additive, false) || !p.Fx.Parametric.On) return p;
        return p with { Tone = p.Tone with { Shape = EqShape.Flat, Gains = EqMath.ShapeGains(EqShape.Flat, 0), Drawn = null, DrawnDepth = 100 } };
    }

    public static Profile FromJson(string s) => FromJson(Json.Parse(s));

    public static Profile FromJson(JsonObject o)
    {
        EqList<float>? g = o.OptArray("gains") is { Count: 10 } a ? a.Select(x => (float)(Json.AsDouble(x) ?? double.NaN)).ToEqList() : null;
        var space = new SpaceConfig(
            J.EnumOr(o.OptString("room"), RoomPreset.Hall), o.OptObject("controls") is { } cj ? Controls(cj) : RoomPreset.Hall.Controls(),
            J.EnumOr(o.OptString("virtMode2"), VirtMode.Auto), o.OptFloat("virtStrength", .85),
            Math.Clamp(o.OptInt("amount", 68), 0, 100), o.ContainsKey("preset") && o["preset"] != null ? o.OptString("preset", "concert") : null);
        var tone = new ToneConfig
        {
            Shape = J.EnumOr(o.OptString("shape"), EqShape.V), Base = J.EnumOr(o.OptString("base"), EqShape.V),
            Depth = Math.Clamp(o.OptInt("depth", 60), 0, 100), Gains = g ?? EqMath.ShapeGains(EqShape.V, 60),
            Bass = Math.Clamp(o.OptInt("bass", 40), 0, 100), Loudness = Math.Clamp(o.OptInt("loudness", 30), 0, 100), Limiter = o.OptBoolean("limiter", true),
            BassFreq = Math.Clamp(o.OptInt("bassFreq", Layers.BassFreqDefault), Layers.BassFreqMin, Layers.BassFreqMax),
            Target = J.EnumOr(o.OptString("target"), TargetCurve.Off),
            BassTilt = Math.Clamp(o.OptFloat("bassTilt", 0), -Layers.TiltMax, Layers.TiltMax),
            TrebleTilt = Math.Clamp(o.OptFloat("trebleTilt", 0), -Layers.TiltMax, Layers.TiltMax),
            Balance = Math.Clamp(o.OptInt("balance", 0), -100, 100), Ddc = DdcFromJson(o.OptObject("ddc")),
            Warmth = Math.Clamp(o.OptInt("warmth", 0), 0, 100), DynBass = Math.Clamp(o.OptInt("dynBass", 0), 0, 100),
            Dynamics = Math.Clamp(o.OptInt("dynamics", 0), 0, 100), Night = o.OptBoolean("night", false),
            Drawn = o.OptArray("drawn") is { Count: 10 } d ? d.Select(x => (float)(Json.AsDouble(x) ?? 0)).ToEqList() : null,
            DrawnDepth = Math.Clamp(o.OptInt("drawnDepth", 100), 0, 100),
        };
        var sw = o.OptObject("switches") is { } j
            ? new Switches(j.OptBoolean("space", true), j.OptBoolean("tone", true), j.OptBoolean("reverb", true), j.OptBoolean("virtualizer", true),
                j.OptBoolean("eq", true), j.OptBoolean("bass", true), j.OptBoolean("loudness", true),
                j.OptBoolean("autoeq", true), j.OptBoolean("ddc", true), j.OptBoolean("comp", true), j.OptBoolean("dynBass", true), j.OptBoolean("warmth", true),
                j.OptBoolean("crossfeed", false), j.OptBoolean("widen", false), j.OptBoolean("convolver", false))
            : new Switches();
        var cap = new CaptureFx();
        if (o.OptObject("capture") is { } k)
        {
            var trimDb = Math.Clamp(k.OptFloat("trimDb", 0), -30f, 0f);
            cap = new CaptureFx(Math.Clamp(k.OptInt("crossfeedMode", 0), 0, CaptureFx.CrossfeedModes.Length - 1), Math.Clamp(k.OptInt("widen", 60), 0, 100),
                k.OptString("convolverFile"), trimDb,
                // before 0.3.3.2 there was no switch and any cut was active
                k.OptBoolean("trimOn", trimDb < 0f));
        }
        var style = o["style"] == null ? null : o.OptString("style");
        return new Profile
        {
            Space = space, Tone = tone, Switches = sw, Style = EffectStyle.All.Any(x => x.Id == style) ? style : null,
            Capture = cap, Fx = FxJson.FromJson(o.OptObject("fx")),
        };
    }

    public static JsonObject Ddc(DdcData d) => new()
    {
        ["name"] = d.Name, ["sr"] = d.SampleRate, ["sections"] = d.Sections, ["gains"] = Json.Array(d.Gains), ["text"] = d.Text,
    };

    public static DdcData? DdcFromJson(JsonObject? o)
    {
        if (o?.OptArray("gains") is not { } a || a.Count != Grid.N) return null;
        return new DdcData(o.OptString("name", "DDC"), o.OptInt("sr", 48000), o.OptInt("sections", 0),
            a.Select(x => (float)(Json.AsDouble(x) ?? double.NaN)).ToEqList(), o.OptString("text"));
    }

    public static JsonObject AutoEq(AutoEqProfile p) => new()
    {
        ["name"] = p.Name, ["source"] = p.Source, ["path"] = p.Path, ["preamp"] = D(p.PreampDb), ["edited"] = p.Edited,
        ["filters"] = Json.Array(p.Filters.Select(f => (JsonNode)new JsonObject
        {
            ["type"] = J.Name(f.Type), ["fc"] = D(f.Fc), ["gain"] = D(f.GainDb), ["q"] = D(f.Q), ["on"] = f.Enabled,
        })),
    };

    public static AutoEqProfile? AutoEq(JsonObject o)
    {
        if (o.OptArray("filters") is not { } a) return null;
        var fl = a.Select(x => x!.AsObject()).Select(f => new ParamFilter(J.EnumOr(f.OptString("type"), FilterType.Pk),
            f.OptFloat("fc", 1000), f.OptFloat("gain", 0), f.OptFloat("q", 1), f.OptBoolean("on", true))).ToEqList();
        return new AutoEqProfile(o.OptString("name"), o.OptString("source"), o.OptString("path"), o.OptFloat("preamp", 0), fl, o.OptBoolean("edited", false));
    }
}
