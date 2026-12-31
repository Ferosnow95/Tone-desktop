using System.Globalization;
using System.Numerics;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Tone.Core;
using Grid = Microsoft.UI.Xaml.Controls.Grid;
using Tone.Services;
using Windows.Gaming.Input;
using Windows.System;

namespace Tone.Controls;

/// <summary>
/// The combined response with the spectrum behind it and its draggable points: the ten equalizer bands, or the
/// parametric bands while that card is open. Axis labels sit outside the plot; nothing is written over it.
/// </summary>
public sealed partial class CurveGraph : UserControl
{
    private const float Pad = 8f, HitHalf = 14f;
    private static readonly float[] AxisHz = [20f, 63f, 200f, 630f, 2000f, 6300f, 20000f];

    private readonly CanvasControl _canvas = new();
    private readonly Canvas _points = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Canvas _yAxis = new() { Width = 28 };
    private readonly Canvas _xAxis = new() { Height = 18 };
    private readonly List<Button> _thumbs = [];
    private readonly SpectrumSmoother _smoother = new();
    private readonly float[] _silence = new float[SpectrumBands.Count];
    private DispatcherTimer? _pad;
    private GamepadButtons _padButtons;
    private bool _padL2, _padR2;

    private CurveData _curve = CurveData.Empty;
    private List<GraphPoint> _nodes = [];
    /// <summary>The ten points while the bands are the ones to drag: shown dimmed.</summary>
    private List<GraphPoint> _dimmed = [];
    private float _range = 12f;
    private bool _parametric;
    private bool _comparing;
    private bool _moving = true;
    private long _frameAt;
    private int _drag = -1;
    private float _dragStartDb, _dragStartGain;

    /// <summary>Set by the page while the Parametric EQ card is the selected one.</summary>
    public bool ParametricSelected
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                Rebuild();
            }
        }
    }

    /// <summary>The original is being listened to: the curve shows flat.</summary>
    public bool Comparing
    {
        get => _comparing;
        set
        {
            _comparing = value;
            Describe();
            _canvas.Invalidate();
        }
    }

    /// <summary>A parametric point was picked on the graph.</summary>
    public event Action? BandPicked;

    /// <summary>X is held on a gamepad (true) or let go.</summary>
    public event Action<bool>? HoldOriginal;

    /// <summary>L1 and R1 on a gamepad step through the groups.</summary>
    public event Action<int>? TabStep;

    public CurveGraph()
    {
        var root = new Grid { ColumnSpacing = 8, RowSpacing = 4 };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var plot = new Grid { CornerRadius = new CornerRadius(6), Children = { _canvas, _points } };
        Grid.SetColumn(plot, 1);
        Grid.SetColumn(_xAxis, 1);
        Grid.SetRow(_xAxis, 1);
        root.Children.Add(_yAxis);
        root.Children.Add(plot);
        root.Children.Add(_xAxis);
        Content = root;

        _canvas.Draw += OnDraw;
        _canvas.SizeChanged += (_, _) => Layout();
        _points.PointerPressed += OnPressed;
        _points.PointerMoved += OnMoved;
        _points.PointerReleased += (_, _) => EndDrag();
        _points.PointerCaptureLost += (_, _) => EndDrag();
        _points.PointerWheelChanged += OnWheel;

        Loaded += (_, _) =>
        {
            Live.Changed += OnChanged;
            Live.UiChanged += OnUi;
            Live.WantSpectrum(true);
            CompositionTarget.Rendering += OnFrame;
            _pad = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _pad.Tick += (_, _) => PollGamepad();
            _pad.Start();
            Rebuild();
        };
        Unloaded += (_, _) =>
        {
            Live.Changed -= OnChanged;
            Live.UiChanged -= OnUi;
            Live.WantSpectrum(false);
            CompositionTarget.Rendering -= OnFrame;
            _pad?.Stop();
            _canvas.RemoveFromVisualTree();
        };
    }

    private void OnChanged(bool rebuild) => Rebuild();

    // the drawing in words, for screen readers and the interface tests
    private void Describe()
    {
        var db = GraphMath.Points(Live.Profile.Tone.Gains).Select(p => (_comparing ? 0f : Response(p.Freq, true)).ToString("0.0", CultureInfo.InvariantCulture));
        var s = _comparing ? default : _surround;
        AutomationProperties.SetItemStatus(this, string.Create(CultureInfo.InvariantCulture,
            $"{string.Join(' ', db)}; surround {s.Halo:0.00} {s.HfDamp:0.00} {s.Outline:0.00}"));
    }

    protected override Microsoft.UI.Xaml.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(CurveGraph owner) : Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer(owner)
    {
        protected override Microsoft.UI.Xaml.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => Microsoft.UI.Xaml.Automation.Peers.AutomationControlType.Group;
        protected override string GetClassNameCore() => nameof(CurveGraph);
    }

    private void OnUi()
    {
        _moving = true;
        _canvas.Invalidate();
    }

    private void Rebuild()
    {
        var p = Live.Profile;
        var autoEq = Live.Cls == DeviceClass.Headphones ? Live.AutoEq?.Profile : null;
        var ddc = Live.Ddc?.Data;
        var plan = EffectPlan.Build(p, cls: Live.Cls, routeKey: Live.Route.Key, autoEq: autoEq, ddc: ddc, additive: true);
        _curve = CurveModel.Build(plan);
        _surround = LookOf(p, plan);
        _parametric = ParametricSelected && p.Fx.Parametric.On;
        // the scale does not move under a point that is being dragged
        if (_drag < 0)
        {
            _range = CurveModel.Range(_curve);
        }
        _nodes = _parametric
            ? p.Fx.Parametric.Bands.Select((b, i) => new GraphPoint(i, b.Freq, b.Type.UsesGain() ? b.GainDb : 0f, b.Q)).ToList()
            : GraphMath.Points(p.Tone.Gains);
        _dimmed = _parametric && p.Switches.EqOn ? GraphMath.Points(p.Tone.Gains) : [];
        Describe();
        SyncThumbs();
        Layout();
    }

    private float Width_ => (float)_canvas.ActualWidth;
    private float Height_ => (float)_canvas.ActualHeight;
    private float X(float f) => Pad + GraphMath.XFraction(f) * (Width_ - 2 * Pad);
    private float Y(float db) => Pad + GraphMath.YFraction(Math.Clamp(db, -_range, _range), _range) * (Height_ - 2 * Pad);
    private float DbAt(float y) => GraphMath.DbAt((y - Pad) / Math.Max(1f, Height_ - 2 * Pad), _range);
    private float FreqAt(float x) => GraphMath.FreqAt(Math.Clamp((x - Pad) / Math.Max(1f, Width_ - 2 * Pad), 0f, 1f));

    private Vector2 At(int i) => new(X(_nodes[i].Freq), Y(Response(_nodes[i].Freq, true)));

    /// <summary>The curve at f; with parametric bands each channel has its own.</summary>
    private float Response(float f, bool left)
    {
        var total = GraphMath.ResponseAt(_curve.Total, f);
        var c = Live.Profile.Fx.Parametric;
        if (!c.On || !Live.Profile.Switches.EqOn || c.Bands.All(b => b.Channel == PeqChannel.Both))
        {
            return total;
        }
        var mean = (Parametric.ResponseDb(c, f, true) + Parametric.ResponseDb(c, f, false)) / 2f;
        return total - mean + Parametric.ResponseDb(c, f, left);
    }

    private static Button Thumb() => new()
    {
        Width = 24,
        Height = 24,
        IsHitTestVisible = false,
        UseSystemFocusVisuals = true,
        CornerRadius = new CornerRadius(12),
        Template = (ControlTemplate)XamlReader.Load(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border Background='Transparent' CornerRadius='12'/></ControlTemplate>"),
    };

    private void SyncThumbs()
    {
        while (_thumbs.Count < _nodes.Count)
        {
            var b = Thumb();
            var index = _thumbs.Count;
            b.KeyDown += (_, e) => OnKey(index, e);
            b.GotFocus += (_, _) => Pick(index);
            _thumbs.Add(b);
            _points.Children.Add(b);
        }
        while (_thumbs.Count > _nodes.Count)
        {
            _points.Children.Remove(_thumbs[^1]);
            _thumbs.RemoveAt(_thumbs.Count - 1);
        }
        for (var i = 0; i < _nodes.Count; i++)
        {
            var n = _nodes[i];
            AutomationProperties.SetName(_thumbs[i], $"{Fmt.Hz(n.Freq)}, {Fmt.Db1(n.GainDb)}");
        }
    }

    private void Pick(int i)
    {
        if (_parametric && Live.Band != i)
        {
            Live.Band = i;
            BandPicked?.Invoke();
        }
        _canvas.Invalidate();
    }

    private void Layout()
    {
        if (Width_ <= 0 || Height_ <= 0)
        {
            return;
        }
        _points.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, Width_, Height_) };
        for (var i = 0; i < _thumbs.Count; i++)
        {
            var at = At(i);
            Canvas.SetLeft(_thumbs[i], at.X - 12);
            Canvas.SetTop(_thumbs[i], at.Y - 12);
        }
        _yAxis.Children.Clear();
        foreach (var db in new[] { _range, _range / 2, 0f, -_range / 2, -_range })
        {
            var t = Ui.Label(db == 0 ? "0" : (db > 0 ? "" : "−") + Math.Abs(db).ToString("0", CultureInfo.InvariantCulture));
            t.Width = 24;
            t.TextAlignment = TextAlignment.Right;
            Canvas.SetTop(t, Math.Clamp(Y(db) - 8, 0, Height_ - 16));
            _yAxis.Children.Add(t);
        }
        _xAxis.Children.Clear();
        for (var i = 0; i < AxisHz.Length; i++)
        {
            var f = AxisHz[i];
            var t = Ui.Label(f < 1000 ? f.ToString("0", CultureInfo.InvariantCulture) : (f / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k");
            t.Width = 36;
            t.TextAlignment = i == 0 ? TextAlignment.Left : i == AxisHz.Length - 1 ? TextAlignment.Right : TextAlignment.Center;
            var x = X(f) - 18;
            Canvas.SetLeft(t, i == 0 ? X(f) - Pad : i == AxisHz.Length - 1 ? X(f) - 36 + Pad : x);
            _xAxis.Children.Add(t);
        }
        _canvas.Invalidate();
    }

    // Spectrum: stepped once per displayed frame, drawn only while something moves.

    private void OnFrame(object? sender, object e)
    {
        var now = Environment.TickCount64;
        var dt = Math.Clamp((now - _frameAt) / 1000f, 0.001f, 0.1f);
        _frameAt = now;
        if (StepSurround(dt))
        {
            _canvas.Invalidate();
        }
        if (Live.Ui.SpectrumStyle == UiSettings.SpectrumOff)
        {
            return;
        }
        var target = Live.SelectedPlays && Live.State?.Spectrum is { Length: SpectrumBands.Count } s ? s : _silence;
        var moving = _smoother.Step(target, dt, Live.Ui.SpectrumSpeed);
        if (moving || _moving)
        {
            _canvas.Invalidate();
        }
        _moving = moving;
    }

    private void DrawSpectrum(Microsoft.Graphics.Canvas.CanvasDrawingSession ds, CanvasControl sender, Windows.UI.Color colour)
    {
        var ui = Live.Ui;
        if (ui.SpectrumStyle == UiSettings.SpectrumOff)
        {
            return;
        }
        float w = (float)sender.Size.Width, h = (float)sender.Size.Height;
        var step = w / SpectrumBands.Count;
        float Top(float v) => h - v * h * .92f;
        if (ui.SpectrumStyle == 0)
        {
            for (var i = 0; i < SpectrumBands.Count; i++)
            {
                if (_smoother.Level[i] > 0)
                {
                    ds.FillRectangle(i * step + 1, Top(_smoother.Level[i]), Math.Max(1, step - 2), h - Top(_smoother.Level[i]), colour);
                }
            }
        }
        else
        {
            using var path = new CanvasPathBuilder(sender);
            var filled = ui.SpectrumStyle == 1;
            path.BeginFigure(0, filled ? h : Top(_smoother.Level[0]));
            for (var i = 0; i < SpectrumBands.Count; i++)
            {
                path.AddLine((i + .5f) * step, Top(_smoother.Level[i]));
            }
            path.AddLine(w, Top(_smoother.Level[^1]));
            if (filled)
            {
                path.AddLine(w, h);
            }
            path.EndFigure(filled ? CanvasFigureLoop.Closed : CanvasFigureLoop.Open);
            using var geometry = CanvasGeometry.CreatePath(path);
            if (filled)
            {
                ds.FillGeometry(geometry, colour);
            }
            else
            {
                ds.DrawGeometry(geometry, colour, 1.5f);
            }
        }
        if (ui.PeakHold)
        {
            for (var i = 0; i < SpectrumBands.Count; i++)
            {
                if (_smoother.Peak[i] > .01f)
                {
                    ds.FillRectangle(i * step + 1, Top(_smoother.Peak[i]), Math.Max(1, step - 2), 2, colour);
                }
            }
        }
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        float w = (float)sender.Size.Width, h = (float)sender.Size.Height;
        ds.Clear(ThemeColor.Of("ToneShellBrush"));
        var grid = ThemeColor.Of("ToneDividerBrush");
        foreach (var f in AxisHz[1..^1])
        {
            ds.DrawLine(X(f), 0, X(f), h, grid, 1);
        }
        foreach (var db in new[] { _range / 2, -_range / 2 })
        {
            ds.DrawLine(0, Y(db), w, Y(db), grid, 1);
        }
        ds.DrawLine(0, Y(0), w, Y(0), ThemeColor.Of("ToneStrongBorderBrush"), 1);

        var over = Live.Ui.SpectrumOver;
        if (!over)
        {
            DrawSpectrum(ds, sender, ThemeColor.Of("ToneLabelBrush", 48));
        }
        DrawSurround(ds, sender, w);
        var accent = ThemeColor.Of("ToneAccentBrush");
        var channels = Live.Profile.Fx.Parametric.On && Live.Profile.Fx.Parametric.Bands.Any(b => b.Channel != PeqChannel.Both);
        for (var side = channels ? 1 : 0; side >= 0; side--)
        {
            using var path = new CanvasPathBuilder(sender);
            const int steps = 160;
            for (var i = 0; i <= steps; i++)
            {
                var x = w * i / steps;
                var db = _comparing ? 0f : Response(FreqAt(x), side == 0);
                if (i == 0)
                {
                    path.BeginFigure(x, Y(db));
                }
                else
                {
                    path.AddLine(x, Y(db));
                }
            }
            path.EndFigure(CanvasFigureLoop.Open);
            using var geometry = CanvasGeometry.CreatePath(path);
            using var style = new CanvasStrokeStyle { DashStyle = side == 1 ? CanvasDashStyle.Dash : CanvasDashStyle.Solid };
            ds.DrawGeometry(geometry, _comparing ? ThemeColor.Of("ToneLabelBrush") : accent, 2, style);
        }
        if (over)
        {
            DrawSpectrum(ds, sender, ThemeColor.Of("ToneTextBrush", 72));
        }
        if (_comparing)
        {
            return;
        }
        var fill = ThemeColor.Of("ToneShellBrush");
        var ring = ThemeColor.Of("ToneTextBrush");
        foreach (var n in _dimmed)
        {
            var at = new Vector2(X(n.Freq), Y(Response(n.Freq, true)));
            var grey = ThemeColor.Of("ToneLabelBrush", 110);
            ds.FillCircle(at, 4, fill);
            ds.DrawCircle(at, 4, grey, 1.5f);
        }
        for (var i = 0; i < _nodes.Count; i++)
        {
            var at = At(i);
            var picked = _parametric && i == Live.Band;
            ds.FillCircle(at, 5, picked ? accent : fill);
            ds.DrawCircle(at, 5, ring, 2);
        }
    }

    // Editing

    private void SetPoint(int i, float freq, float gain, float? q, bool rebuild)
    {
        if (_parametric)
        {
            Live.Edit(p =>
            {
                var c = p.Fx.Parametric;
                if (i >= c.Bands.Count)
                {
                    return p;
                }
                var bands = c.Bands.ToList();
                var b = bands[i];
                bands[i] = (b with { Freq = freq, GainDb = b.Type.UsesGain() ? gain : b.GainDb, Q = q ?? b.Q }).Clamped();
                return p with { Fx = p.Fx with { Parametric = c with { Bands = bands.ToEqList() } } };
            }, rebuild);
        }
        else
        {
            Live.Edit(p =>
            {
                var gains = p.Tone.Gains.ToList();
                gains[i] = EqMath.ClampGain(gain);
                return p with { Tone = p.Tone with { Shape = EqShape.Custom, Gains = gains.ToEqList() } };
            }, rebuild);
        }
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var at = e.GetCurrentPoint(_points).Position;
        var i = GraphMath.Hit(
            Enumerable.Range(0, _nodes.Count).Select(k => At(k).X).ToArray(),
            Enumerable.Range(0, _nodes.Count).Select(k => At(k).Y).ToArray(),
            (float)at.X, (float)at.Y, HitHalf);
        if (i < 0 || _comparing)
        {
            return;
        }
        _drag = i;
        _dragStartDb = DbAt((float)at.Y);
        _dragStartGain = _nodes[i].GainDb;
        _points.CapturePointer(e.Pointer);
        _thumbs[i].Focus(FocusState.Pointer);
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_drag < 0 || _drag >= _nodes.Count)
        {
            return;
        }
        var at = e.GetCurrentPoint(_points).Position;
        var gain = GraphMath.DragGain(_dragStartGain, _dragStartDb, DbAt((float)at.Y));
        var freq = _parametric ? FreqAt((float)at.X) : _nodes[_drag].Freq;
        SetPoint(_drag, freq, gain, null, false);
        e.Handled = true;
    }

    private void EndDrag()
    {
        if (_drag < 0)
        {
            return;
        }
        _drag = -1;
        Live.Edit(p => p);
    }

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        var i = Live.Band;
        if (!_parametric || i < 0 || i >= _nodes.Count)
        {
            return;
        }
        var n = _nodes[i];
        var up = e.GetCurrentPoint(_points).Properties.MouseWheelDelta > 0;
        SetPoint(i, n.Freq, n.GainDb, n.Q * (up ? 1 / 1.15f : 1.15f), false);
        e.Handled = true;
    }

    private void Apply(int i, GraphKey key)
    {
        if (i < 0 || i >= _nodes.Count)
        {
            return;
        }
        var n = _nodes[i];
        var q = n.Q ?? 1f;
        switch (key)
        {
            case GraphKey.PrevPoint:
                _thumbs[(i + _nodes.Count - 1) % _nodes.Count].Focus(FocusState.Keyboard);
                break;
            case GraphKey.NextPoint:
                _thumbs[(i + 1) % _nodes.Count].Focus(FocusState.Keyboard);
                break;
            case GraphKey.GainUp:
                SetPoint(i, n.Freq, n.GainDb + GamepadKeys.GainStep, null, false);
                break;
            case GraphKey.GainDown:
                SetPoint(i, n.Freq, n.GainDb - GamepadKeys.GainStep, null, false);
                break;
            case GraphKey.FreqUp:
                SetPoint(i, n.Freq * 1.06f, n.GainDb, null, false);
                break;
            case GraphKey.FreqDown:
                SetPoint(i, n.Freq / 1.06f, n.GainDb, null, false);
                break;
            case GraphKey.Wider:
                SetPoint(i, n.Freq, n.GainDb, q / 1.15f, false);
                break;
            case GraphKey.Narrower:
                SetPoint(i, n.Freq, n.GainDb, q * 1.15f, false);
                break;
        }
    }

    private GraphKey Map(PadKey k) => _parametric ? GamepadKeys.Parametric(true, k) : GamepadKeys.Graph(true, k);

    private void OnKey(int i, KeyRoutedEventArgs e)
    {
        PadKey? k = e.Key switch
        {
            VirtualKey.Left => PadKey.DpadLeft,
            VirtualKey.Right => PadKey.DpadRight,
            VirtualKey.Up => PadKey.DpadUp,
            VirtualKey.Down => PadKey.DpadDown,
            VirtualKey.PageUp => PadKey.R2,
            VirtualKey.PageDown => PadKey.L2,
            VirtualKey.Enter => PadKey.Enter,
            _ => null,
        };
        if (k is { } key)
        {
            Apply(i, Map(key));
            e.Handled = true;
        }
    }

    private void PollGamepad()
    {
        if (App.Main?.IsActive != true || Gamepad.Gamepads.Count == 0 || XamlRoot == null)
        {
            _padButtons = GamepadButtons.None;
            return;
        }
        var r = Gamepad.Gamepads[0].GetCurrentReading();
        var now = r.Buttons;
        var pressed = now & ~_padButtons;
        var released = _padButtons & ~now;
        _padButtons = now;
        bool l2 = r.LeftTrigger > .5, r2 = r.RightTrigger > .5;
        bool l2Pressed = l2 && !_padL2, r2Pressed = r2 && !_padR2;
        (_padL2, _padR2) = (l2, r2);

        if (pressed.HasFlag(GamepadButtons.X))
        {
            HoldOriginal?.Invoke(true);
        }
        if (released.HasFlag(GamepadButtons.X))
        {
            HoldOriginal?.Invoke(false);
        }
        if (pressed.HasFlag(GamepadButtons.LeftShoulder))
        {
            TabStep?.Invoke(-1);
        }
        if (pressed.HasFlag(GamepadButtons.RightShoulder))
        {
            TabStep?.Invoke(1);
        }

        var focused = FocusManager.GetFocusedElement(XamlRoot) is Button b ? _thumbs.IndexOf(b) : -1;
        if (focused < 0)
        {
            if (pressed.HasFlag(GamepadButtons.A) && _thumbs.Count > 0)
            {
                _thumbs[0].Focus(FocusState.Keyboard);
            }
            return;
        }
        void Send(bool on, PadKey k)
        {
            if (!on)
            {
                return;
            }
            var key = Map(k);
            if (key == GraphKey.Leave)
            {
                FocusManager.TryMoveFocus(FocusNavigationDirection.Next, new FindNextElementOptions { SearchRoot = XamlRoot.Content });
            }
            else
            {
                Apply(focused, key);
            }
        }
        Send(pressed.HasFlag(GamepadButtons.DPadLeft), PadKey.DpadLeft);
        Send(pressed.HasFlag(GamepadButtons.DPadRight), PadKey.DpadRight);
        Send(pressed.HasFlag(GamepadButtons.DPadUp), PadKey.DpadUp);
        Send(pressed.HasFlag(GamepadButtons.DPadDown), PadKey.DpadDown);
        Send(pressed.HasFlag(GamepadButtons.A), PadKey.A);
        Send(pressed.HasFlag(GamepadButtons.Y), PadKey.Y);
        Send(pressed.HasFlag(GamepadButtons.B), PadKey.B);
        Send(l2Pressed, PadKey.L2);
        Send(r2Pressed, PadKey.R2);
    }
}
