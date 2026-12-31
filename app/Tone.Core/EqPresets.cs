namespace Tone.Core;

/// <summary>A named set of parametric bands.</summary>
public sealed record EqPreset(string Id, string Name, EqList<PeqBand> Bands);

/// <summary>Ready-made starting points for the parametric EQ.</summary>
public static class EqPresets
{
    public const string OwnName = "Your bands";

    private static PeqBand Low(float f, float g, float q = .8f) => new(PeqType.LowShelf, f, g, q);
    private static PeqBand Peak(float f, float g, float q = 1f) => new(PeqType.Peak, f, g, q);
    private static PeqBand High(float f, float g, float q = .8f) => new(PeqType.HighShelf, f, g, q);
    private static EqPreset Of(string id, string name, params PeqBand[] bands) => new(id, name, bands.ToEqList());

    public static readonly IReadOnlyList<EqPreset> All =
    [
        Of("acoustic", "Acoustic", Low(90, 2), Peak(250, -1.5f), Peak(2500, 2, .8f), High(9000, 2.5f)),
        Of("bass", "Bass boost", Low(110, 6), Peak(60, 2), Peak(320, -2)),
        Of("classical", "Classical", Low(80, 1.5f), Peak(400, -1, .7f), Peak(3000, -1.5f, .8f), High(11000, 3)),
        Of("electronic", "Electronic", Low(70, 5), Peak(400, -2.5f, .9f), Peak(2000, -.5f), Peak(5500, 2.5f), High(12000, 4)),
        Of("hiphop", "Hip-hop", Low(90, 5.5f), Peak(180, 1.5f), Peak(600, -2), Peak(2800, -.5f), High(8000, 1.5f)),
        Of("jazz", "Jazz", Low(120, 3, .7f), Peak(500, 1, .7f), Peak(2000, -2, .9f), High(8000, 1.5f)),
        Of("latenight", "Late night", Low(100, -4), Peak(2000, 2.5f, .7f), High(7000, -3)),
        Of("latin", "Latin", Low(100, 3.5f), Peak(350, -1.5f), Peak(1200, -1), Peak(3500, 3), High(10000, 2)),
        Of("metal", "Metal", Low(100, 4), Peak(500, -4, .8f), Peak(1500, -1), Peak(4000, 3.5f, 1.2f), High(10000, 1.5f)),
        Of("podcast", "Podcast", Low(120, -3), Peak(300, -2), Peak(1800, 3, .8f), Peak(5000, 1, 1.2f), High(9000, -2)),
        Of("pop", "Pop", Low(80, -1.5f), Peak(250, 1, .9f), Peak(1200, 3.5f, .7f), Peak(5000, 1.5f), High(12000, 1)),
        Of("rnb", "R&B", Low(75, 4.5f), Peak(150, 2.5f, .9f), Peak(900, -2.5f, .8f), Peak(3000, 1), High(10000, 3)),
        Of("rock", "Rock", Low(100, 3), Peak(700, -2.5f, .9f), Peak(2500, 2), High(7000, 3)),
        Of("small", "Small speakers", Low(70, -4), Peak(140, 5, 1.2f), Peak(350, 2), Peak(3000, 2, .8f), High(10000, 3)),
        Of("treble", "Treble boost", Peak(2500, 1.5f, .8f), Peak(5000, 3, .9f), High(8000, 5.5f)),
        Of("vocal", "Vocal clarity", Low(140, -3.5f), Peak(350, -2, 1.2f), Peak(1200, 2), Peak(3000, 4.5f), High(10000, 1)),
    ];

    public static EqPreset? Find(string? id) => All.FirstOrDefault(p => p.Id == id);

    /// <summary>Puts a preset's bands in place and switches Parametric on; null brings the user's own bands back.</summary>
    public static ParametricConfig Apply(ParametricConfig c, EqPreset? preset) => preset == null
        ? c.Preset == null ? c : c with { Bands = c.Own ?? EqList<PeqBand>.Empty, Preset = null, Own = null }
        : c with { On = true, Bands = preset.Bands, Preset = preset.Id, Own = c.Preset == null ? c.Bands : c.Own };

    /// <summary>What the drop-down reads.</summary>
    public static string NameOf(ParametricConfig c) =>
        Find(c.Preset) is not { } p ? OwnName : p.Bands.Equals(c.Bands) ? p.Name : p.Name + ", edited";
}
