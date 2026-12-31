using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Tone.Core;
using Tone.Services;

namespace Tone.Controls;

// The space effects on the graph: a band around the response and a line outside it, as SurroundLook says.
public sealed partial class CurveGraph
{
    private SurroundLook _surround, _surroundShown;

    private static SurroundLook LookOf(Profile p, EffectPlan plan)
    {
        var depth = 0f;
        if (p.Fx.LiveProg.DepthOn)
        {
            var values = p.Fx.LiveProg.Values.GetValueOrDefault(LiveProgConfig.DepthId) ?? EqMap<string, float>.Empty;
            depth = Live.Repo.Params(LiveProgConfig.DepthId, values) is [var q, ..] && q.Max > q.Min
                ? .15f + .85f * (float)((q.Value - q.Min) / (q.Max - q.Min))
                : .5f;
        }
        return SurroundLook.Of(p, plan, depth);
    }

    /// <summary>One step of the way to the new figures; false once there.</summary>
    private bool StepSurround(float dt)
    {
        var (a, b) = (_surroundShown, _surround);
        if (a == b)
        {
            return false;
        }
        var k = Live.Ui.ReduceMotion ? 1f : Math.Min(1f, dt * 12f);
        float To(float from, float to) => Math.Abs(to - from) < .003f ? to : from + (to - from) * k;
        _surroundShown = new SurroundLook(To(a.Halo, b.Halo), To(a.HfDamp, b.HfDamp), To(a.Outline, b.Outline));
        return true;
    }

    private void DrawSurround(CanvasDrawingSession ds, ICanvasResourceCreator creator, float w)
    {
        var look = _surroundShown;
        if (look.Nothing || _comparing)
        {
            return;
        }
        const int steps = 160;
        var half = look.Halo < .005f ? 0f : 3f + 14f * look.Halo;
        float from = X(1000f), to = X(20000f);
        var at = new Vector2[steps + 1];
        var wide = new float[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var x = w * i / steps;
            at[i] = new Vector2(x, Y(Response(FreqAt(x), true)));
            // damping takes the top end of the tail away
            wide[i] = half * (1f - .8f * look.HfDamp * Math.Clamp((x - from) / Math.Max(1f, to - from), 0f, 1f));
        }
        if (half > 0f)
        {
            using var path = new CanvasPathBuilder(creator);
            path.BeginFigure(at[0].X, at[0].Y - wide[0]);
            for (var i = 1; i <= steps; i++)
            {
                path.AddLine(at[i].X, at[i].Y - wide[i]);
            }
            for (var i = steps; i >= 0; i--)
            {
                path.AddLine(at[i].X, at[i].Y + wide[i]);
            }
            path.EndFigure(CanvasFigureLoop.Closed);
            using var band = CanvasGeometry.CreatePath(path);
            ds.FillGeometry(band, ThemeColor.Of("ToneAccentBrush", 51));
        }
        if (look.Outline >= .005f)
        {
            var line = ThemeColor.Of("ToneAccentBrush", 160);
            for (var i = 1; i <= steps; i++)
            {
                Vector2 a = new(0, wide[i - 1] + 3f + 16f * look.Outline), b = new(0, wide[i] + 3f + 16f * look.Outline);
                ds.DrawLine(at[i - 1] - a, at[i] - b, line, 1);
                ds.DrawLine(at[i - 1] + a, at[i] + b, line, 1);
            }
        }
    }
}
