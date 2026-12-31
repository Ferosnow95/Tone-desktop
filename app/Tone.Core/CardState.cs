namespace Tone.Core;

/// <summary>
/// An effect that is switched on but has nothing to do is shown as off. Switching it on from there gives it a moderate
/// amount. What is stored does not change: this only reads and writes the existing settings.
/// </summary>
public static class CardState
{
    public const int Compression = 30;
    /// <summary>Bass, loudness and dynamic bass are stored in tenths of a dB.</summary>
    public const int Bass = 40, Loudness = 30, DynBass = 50;
    public const int Warmth = 35;
    public const int VirtualBass = 25;

    /// <summary>The cards this covers.</summary>
    public static readonly IReadOnlyList<string> Cards = ["comp", "dynbass", "warmth", "bass", "loudness", "vbass", "ddc", "autoeq", "convolver"];

    public static bool IsOn(string card, Profile p, bool hasAutoEq = false, bool hasDdc = false) => card switch
    {
        "comp" => p.Switches.Comp && (p.Tone.Dynamics > 0 || p.Tone.Night),
        "dynbass" => p.Switches.DynBass && p.Tone.DynBass > 0,
        "warmth" => p.Switches.Warmth && p.Tone.Warmth > 0,
        "bass" => p.Switches.Bass && p.Tone.Bass > 0,
        "loudness" => p.Switches.Loudness && p.Tone.Loudness > 0,
        "vbass" => p.Fx.VirtualBass.On && p.Fx.VirtualBass.Strength > 0,
        "ddc" => p.Switches.Ddc && (hasDdc || p.Tone.Ddc != null),
        "autoeq" => p.Switches.Autoeq && hasAutoEq,
        "convolver" => p.Switches.Convolver && p.Capture.ConvolverFile.Length > 0,
        _ => throw new ArgumentException("Unknown card " + card, nameof(card)),
    };

    /// <summary>True when switching the card on needs a file or profile to be picked first.</summary>
    public static bool NeedsPick(string card, Profile p, bool hasAutoEq = false, bool hasDdc = false) => card switch
    {
        "ddc" => !hasDdc && p.Tone.Ddc == null,
        "autoeq" => !hasAutoEq,
        "convolver" => p.Capture.ConvolverFile.Length == 0,
        _ => false,
    };

    public static Profile Set(string card, Profile p, bool on) => card switch
    {
        "comp" => p with
        {
            Switches = p.Switches with { Comp = on },
            Tone = on && p.Tone.Dynamics <= 0 && !p.Tone.Night ? p.Tone with { Dynamics = Compression } : p.Tone,
        },
        "dynbass" => p with { Switches = p.Switches with { DynBass = on }, Tone = on && p.Tone.DynBass <= 0 ? p.Tone with { DynBass = DynBass } : p.Tone },
        "warmth" => p with { Switches = p.Switches with { Warmth = on }, Tone = on && p.Tone.Warmth <= 0 ? p.Tone with { Warmth = Warmth } : p.Tone },
        "bass" => p with { Switches = p.Switches with { Bass = on }, Tone = on && p.Tone.Bass <= 0 ? p.Tone with { Bass = Bass } : p.Tone },
        "loudness" => p with { Switches = p.Switches with { Loudness = on }, Tone = on && p.Tone.Loudness <= 0 ? p.Tone with { Loudness = Loudness } : p.Tone },
        "vbass" => p with
        {
            Fx = p.Fx with
            {
                VirtualBass = p.Fx.VirtualBass with { On = on, Strength = on && p.Fx.VirtualBass.Strength <= 0 ? VirtualBass : p.Fx.VirtualBass.Strength },
            },
        },
        "ddc" => p with { Switches = p.Switches with { Ddc = on } },
        "autoeq" => p with { Switches = p.Switches with { Autoeq = on } },
        "convolver" => p with { Switches = p.Switches with { Convolver = on } },
        _ => throw new ArgumentException("Unknown card " + card, nameof(card)),
    };
}
