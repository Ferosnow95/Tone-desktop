namespace Tone.Core;

/// <summary>
/// How much the space effects do, as the graph draws it: a band around the response (Halo, narrowing towards the
/// highs with HfDamp) and a line outside it for the effects that widen. All 0..1; the phone's reverb figures.
/// </summary>
public readonly record struct SurroundLook(float Halo, float HfDamp, float Outline)
{
    public bool Nothing => Halo < .005f && Outline < .005f;

    /// <summary>The engine's own reverbs: decay in seconds, wet level in dB and the damping corner in Hz.</summary>
    private static (float Decay, float Wet, float DampHz) Studio(int preset) => preset switch
    {
        0 => (3.2f, 0, 7000), 1 => (2.1f, -8, 9000), 2 => (2.3f, -8, 7000), 4 => (2.9f, -8, 6000), 5 => (3.8f, -8, 9000),
        7 => (.5f, -8, 18000), 8 => (.5f, -8, 10000), 9 => (.8f, -8, 18000), 11 => (1.8f, -8, 16000),
        15 => (1.8f, -8, 16000), 16 => (1.9f, -8, 9000), 17 => (12, -5, 10000), 18 => (30, -5, 9000),
        // the two "modern" ones are not in that table
        19 => (2.5f, -8, 9000), _ => (.8f, -8, 9000),
    };

    /// <param name="depth">Depth surround's strength, 0 when it is off.</param>
    public static SurroundLook Of(Profile p, EffectPlan plan, float depth)
    {
        float halo = 0, damp = 0;
        var sw = p.Switches;
        if (p.Fx.Reverb.UseEngine && sw.ReverbOn && p.Space.Amount > 0)
        {
            var (decay, wet, hz) = Studio(p.Fx.Reverb.Preset);
            halo = CurveModel.Halo((int)(wet * 100), (int)(decay * 1000));
            damp = Math.Clamp((18000 - hz) / 13000f, 0f, 1f);
        }
        else if (plan.Reverb is { } r)
        {
            halo = CurveModel.Halo(r);
            damp = CurveModel.HfDamp(r.RoomHfMb);
        }
        var virt = plan.Virt is { } v ? v.Strength / 1000f : 0f;
        var widen = sw.WidenOn ? p.Capture.Widen / 100f : 0f;
        var rest = 1f;
        foreach (var x in new[] { virt, widen, depth }) rest *= 1f - Math.Clamp(x, 0f, 1f);
        return new SurroundLook(halo, damp, 1f - rest);
    }
}
