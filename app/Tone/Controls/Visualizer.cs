using System.Numerics;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tone.Core;
using Tone.Services;

namespace Tone.Controls;

/// <summary>One of the five outlines, moving with the music unless motion is reduced here or in Windows.</summary>
public sealed partial class Visualizer : UserControl
{
    private readonly CanvasControl _canvas = new();
    private readonly Windows.UI.ViewManagement.UISettings _system = new();
    private float _time, _energy;
    private long _frameAt;
    private bool _wanted;
    private bool _inView = true;

    public Visualizer()
    {
        Content = _canvas;
        AutomationProperties.SetName(this, "Visualizer");
        _canvas.Draw += OnDraw;
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => Want(Seen));
        // scrolled away is as good as hidden
        EffectiveViewportChanged += (_, e) =>
        {
            var v = e.EffectiveViewport;
            _inView = !v.IsEmpty && v.Top < ActualHeight && v.Bottom > 0;
            Want(Seen);
        };
        Loaded += (_, _) =>
        {
            Want(Seen);
            Live.UiChanged += _canvas.Invalidate;
            CompositionTarget.Rendering += OnFrame;
        };
        Unloaded += (_, _) =>
        {
            Want(false);
            Live.UiChanged -= _canvas.Invalidate;
            CompositionTarget.Rendering -= OnFrame;
            _canvas.RemoveFromVisualTree();
        };
    }

    private bool Seen => _inView && Visibility == Microsoft.UI.Xaml.Visibility.Visible;

    private void Want(bool on)
    {
        if (on != _wanted)
        {
            _wanted = on;
            Live.WantSpectrum(on);
        }
    }

    private bool Still => Live.Ui.ReduceMotion || !_system.AnimationsEnabled;

    private void OnFrame(object? sender, object e)
    {
        var now = Environment.TickCount64;
        var dt = Math.Clamp((now - _frameAt) / 1000f, 0.001f, 0.1f);
        _frameAt = now;
        if (!_wanted || Still)
        {
            return;
        }
        var bands = Live.SelectedPlays ? Live.State?.Spectrum : null;
        var target = bands is { Length: > 0 } ? Math.Clamp(bands.Average() * 1.6f, 0f, 1f) : 0f;
        var energy = _energy + (target - _energy) * Math.Min(1f, dt * 8f);
        if (energy < 0.002f && target == 0f && _energy == 0f)
        {
            return;
        }
        _energy = energy < 0.002f ? 0f : energy;
        _time += dt * Live.Ui.Speed;
        _canvas.Invalidate();
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var centre = new Vector2((float)sender.Size.Width / 2, (float)sender.Size.Height / 2);
        var radius = Math.Min(centre.X, centre.Y) / 1.25f * Live.Ui.Size;
        var still = Still;
        var e = still ? 0f : _energy * Live.Ui.Amplitude;
        using var path = new CanvasPathBuilder(sender);
        const int steps = 240;
        for (var i = 0; i < steps; i++)
        {
            var q = i * MathF.Tau / steps;
            var r = radius * HeroShapes.Radius(Live.Ui.Hero, q, still ? 0f : _time, e);
            var at = centre + new Vector2(MathF.Cos(q), MathF.Sin(q)) * r;
            if (i == 0)
            {
                path.BeginFigure(at);
            }
            else
            {
                path.AddLine(at);
            }
        }
        path.EndFigure(CanvasFigureLoop.Closed);
        using var shape = CanvasGeometry.CreatePath(path);
        args.DrawingSession.FillGeometry(shape, ThemeColor.Of("ToneRaisedBrush"));
        args.DrawingSession.DrawGeometry(shape, ThemeColor.Of("ToneTextSecondaryBrush"), 2);
    }
}
