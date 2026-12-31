using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Tone.Core;
using Tone.Services;

namespace Tone.Controls;

/// <summary>Left and right output levels with a held peak and a clip light each.</summary>
public sealed partial class LevelMeters : UserControl
{
    private const float BottomDb = -48f;
    private readonly CanvasControl _canvas = new();
    private MeterSnapshot? _meters;

    public LevelMeters()
    {
        Width = 30;
        Content = _canvas;
        _canvas.Draw += OnDraw;
        AutomationProperties.SetName(this, "Output level");
        Loaded += (_, _) => { Live.StateChanged += Update; Live.Changed += OnChanged; Update(); };
        Unloaded += (_, _) =>
        {
            Live.StateChanged -= Update;
            Live.Changed -= OnChanged;
            _canvas.RemoveFromVisualTree();
        };
    }

    private void OnChanged(bool rebuild)
    {
        if (rebuild)
        {
            Update();
        }
    }

    private void Update()
    {
        _meters = Live.SelectedPlays ? Live.State?.Meters : null;
        var clipped = _meters is { } m && (m.Clip[0] || m.Clip[1]);
        AutomationProperties.SetHelpText(this, clipped ? "Over full scale" : "");
        _canvas.Invalidate();
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        var h = (float)sender.Size.Height;
        var back = ThemeColor.Of("ToneLine3Brush");
        var fill = ThemeColor.Of("ToneTextBrush");
        var clip = ThemeColor.Of("ToneClippingBrush");
        float top = 12, body = h - top;
        float Y(float db) => top + body * (0f - Math.Clamp(db, BottomDb, 0f)) / -BottomDb;
        for (var ch = 0; ch < 2; ch++)
        {
            var x = ch * 18f;
            ds.FillRoundedRectangle(x, 0, 12, 8, 2, 2, _meters?.Clip[ch] == true ? clip : back);
            ds.FillRoundedRectangle(x, top, 12, body, 2, 2, back);
            if (_meters is not { } m || m.Output[ch] <= BottomDb)
            {
                continue;
            }
            var y = Y(m.Output[ch]);
            ds.FillRoundedRectangle(x, y, 12, h - y, 2, 2, fill);
            if (m.Hold[ch] > BottomDb)
            {
                ds.FillRectangle(x, Y(m.Hold[ch]), 12, 2, m.Hold[ch] >= 0 ? clip : fill);
            }
        }
    }
}

/// <summary>Theme brushes as plain colours for drawing.</summary>
internal static class ThemeColor
{
    public static Windows.UI.Color Of(string brush, byte alpha = 255)
    {
        var c = ((Microsoft.UI.Xaml.Media.SolidColorBrush)ToneBrushes.Get(brush)).Color;
        c.A = alpha;
        return c;
    }
}
