using System.Text.Json.Nodes;

namespace Tone.Core;

/// <summary>Look-and-feel options: hero shape, its motion and size, the graph spectrum and theming.</summary>
public sealed record UiSettings
{
    public static readonly IReadOnlyList<string> SpectrumStyles = ["Bars", "Filled", "Line", "Off"];
    public const int SpectrumOff = 3;
    public static readonly IReadOnlyList<string> Themes = ["graphite", "ocean", "ember", "forest", "violet", "mono", "system"];

    /// <summary>0 Subtle, 1 Normal, 2 Lively.</summary>
    public int Motion { get; init; }
    /// <summary>0.5..1.5.</summary>
    public float Speed { get; init; } = 1f;
    /// <summary>0.6..1.0 of the space available.</summary>
    public float Size { get; init; } = 1f;
    public bool ReduceMotion { get; init; }
    /// <summary>0 arc, 1 notch, 2 fill, 3 lobes.</summary>
    public int Indicator { get; init; }
    public bool MatchApp { get; init; } = true;
    public string Theme { get; init; } = "graphite";
    public int SpectrumStyle { get; init; }
    public bool SpectrumOver { get; init; }
    /// <summary>1..10.</summary>
    public int SpectrumSpeed { get; init; } = 5;
    public bool PeakHold { get; init; } = true;
    /// <summary>Index into <see cref="HeroShapes.Names"/>.</summary>
    public int Hero { get; init; }
    /// <summary>Effect cards the user opened (true) or closed (false) while their effect was on.</summary>
    public EqMap<string, bool> Cards { get; init; } = EqMap<string, bool>.Empty;
    public bool DockOpen { get; init; } = true;

    /// <summary>Amplitude multiplier for the shape's reaction to the music.</summary>
    public float Amplitude => ReduceMotion ? 0f : Motion switch { 0 => .35f, 1 => .65f, _ => 1f };

    public string ToJson()
    {
        var cards = new JsonObject();
        foreach (var (k, v) in Cards) cards[k] = v;
        return new JsonObject
        {
            ["motion"] = Motion, ["speed"] = (double)Speed, ["size"] = (double)Size, ["reduce"] = ReduceMotion, ["indicator"] = Indicator,
            ["match"] = MatchApp, ["theme"] = Theme, ["spec"] = SpectrumStyle, ["specOver"] = SpectrumOver, ["specSpeed"] = SpectrumSpeed,
            ["peak"] = PeakHold, ["hero"] = Hero, ["dock"] = DockOpen, ["cards"] = cards,
        }.ToJsonString();
    }

    public static UiSettings FromJson(string? s)
    {
        if (s == null || Json.TryParse(s) is not { } o) return new UiSettings();
        var theme = o.OptString("theme", "graphite");
        return new UiSettings
        {
            Motion = Math.Clamp(o.OptInt("motion", 0), 0, 2), Speed = Math.Clamp(o.OptFloat("speed", 1.0), .5f, 1.5f),
            Size = Math.Clamp(o.OptFloat("size", 1.0), .6f, 1f), ReduceMotion = o.OptBoolean("reduce", false),
            Indicator = Math.Clamp(o.OptInt("indicator", 0), 0, 3), MatchApp = o.OptBoolean("match", true),
            Theme = Themes.Contains(theme) ? theme : "graphite",
            SpectrumStyle = Math.Clamp(o.OptInt("spec", 0), 0, SpectrumOff), SpectrumOver = o.OptBoolean("specOver", false),
            SpectrumSpeed = Math.Clamp(o.OptInt("specSpeed", 5), 1, 10), PeakHold = o.OptBoolean("peak", true),
            Hero = Math.Clamp(o.OptInt("hero", 0), 0, HeroShapes.Names.Count - 1),
            Cards = o.OptObject("cards") is { } c ? new(c.Select(x => new KeyValuePair<string, bool>(x.Key, c.OptBoolean(x.Key, false)))) : EqMap<string, bool>.Empty,
            DockOpen = o.OptBoolean("dock", true),
        };
    }
}
