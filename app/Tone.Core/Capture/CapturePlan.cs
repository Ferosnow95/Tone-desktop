using System.Text;

namespace Tone.Core;

/// <summary>The current sound mapped onto the engine: what libjamesdsp does and what stays a stage after it.</summary>
public sealed record CapturePlan(
    /// <summary>"GraphicEQ: f g; ..." for the native equalizer, null when no EQ layer is active.</summary>
    string? GraphicEq,
    /// <summary>Gain before the native call: preamp, balance and the meter trim.</summary>
    float GainLeftDb, float GainRightDb,
    /// <summary>Native post gain (loudness).</summary>
    float PostGainDb,
    float LimiterThresholdDb, float LimiterReleaseMs, bool TruePeak,
    int? CrossfeedMode, int? Widen, string? ConvolverFile,
    /// <summary>Reverb, virtualizer, dynamics and their guard limiter, null when none is on.</summary>
    EffectPlan? Session,
    /// <summary>libjamesdsp reverb preset, used when the adjustable reverb is not available.</summary>
    int? NativeReverb, FxPlan Fx)
{
    /// <summary>The native limiter cannot be removed; with the limiter off it only catches overs.</summary>
    public const float OpenThresholdDb = 0f, OpenReleaseMs = 60f;

    public static CapturePlan Build(Profile p, EffectPlan plan, FxEnv? env = null, double fs = Biquad.Fs, FxStatusStore? status = null)
    {
        var built = FxPlan.Build(p, plan, env ?? new FxEnv(), fs, status);
        var sum = new float[Grid.N];
        if (plan.EqStageOn) EqLayersOf(plan, built).CopyTo(sum, 0);
        if (plan.PostStageOn) for (var i = 0; i < sum.Length; i++) sum[i] += plan.PostGains[i];
        var eq = sum.All(x => x == 0f) ? null : GraphicEqText(sum);

        var lim = plan.LimiterCfg;
        var post = Math.Clamp((plan.LoudnessMb ?? 0) / 100f + (plan.Limiter ? lim.PostGainDb : 0f), -15f, 15f);
        // the engine's own reverb replaces the adjustable one
        var reverb = built.Fx.ReverbPreset == null ? plan.Reverb : null;
        var anySession = reverb != null || plan.Virt != null || plan.Mbc.On;
        var session = !anySession ? null : new EffectPlan(
            reverb, plan.Virt, Grid.Zeros(), Grid.Edges, 0f, true, null,
            true, false, Grid.Zeros(), false,
            [0f, 0f], plan.Mbc, new LimiterCfg(lim.AttackMs, lim.ReleaseMs, lim.Ratio, lim.ThresholdDb, 0f), null);
        var sw = p.Switches;
        return new CapturePlan(
            eq, plan.InputGainsDb[0] + p.Capture.Trim, plan.InputGainsDb[1] + p.Capture.Trim, post,
            plan.Limiter ? lim.ThresholdDb : OpenThresholdDb, plan.Limiter ? lim.ReleaseMs : OpenReleaseMs, plan.Limiter,
            sw.CrossfeedOn ? p.Capture.CrossfeedMode : null,
            sw.WidenOn && p.Capture.Widen > 0 ? p.Capture.Widen : null,
            sw.ConvolverOn && p.Capture.ConvolverFile.Length > 0 ? p.Capture.ConvolverFile : null,
            session, null, built.Fx);
    }

    /// <summary>The graphic EQ without the layers that run as exact filters instead.</summary>
    private static float[] EqLayersOf(EffectPlan plan, FxPlan.Built built)
    {
        var b = plan.Breakdown;
        if (b == null || !(built.ExactAutoEq || built.ExactParametric || built.ExactDdc)) return plan.EqGains;
        return Enumerable.Range(0, Grid.N).Select(i =>
        {
            var v = b.Sum[i];
            if (built.ExactAutoEq) v -= b.AutoEq[i];
            if (built.ExactParametric) v -= b.Parametric[i];
            if (built.ExactDdc) v -= b.Ddc[i];
            var g = Math.Clamp(v, EqLayers.MinDb, EqLayers.MaxDb);
            return Math.Abs(g) < 1e-3f ? 0f : g;
        }).ToArray();
    }

    public static string GraphicEqText(float[] gains)
    {
        var s = new StringBuilder("GraphicEQ: ");
        for (var i = 0; i < gains.Length; i++) s.Append(J.F(Grid.Centers[i], 1)).Append(' ').Append(J.F(gains[i], 2)).Append("; ");
        return s.ToString();
    }
}
