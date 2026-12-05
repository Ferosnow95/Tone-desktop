using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Tone.Controls;
using Tone.Engine;
using Tone.Services;

namespace Tone.Views;

/// <summary>Spectrum with the 0 dBFS line, L/R meters with peak hold, clip log and auto-headroom.</summary>
public sealed partial class MonitorPage : Page, IEngineAware
{
    private const double MeterHeight = 200;
    private const double SpecHeight = 160;
    private readonly Rectangle[] _bars = new Rectangle[ToneEngine.SpectrumBands];
    private readonly float[] _levels = new float[ToneEngine.SpectrumBands];
    private readonly Rectangle _left = MakeMeter();
    private readonly Rectangle _right = MakeMeter();
    private readonly TextBlock _peak = Ui.Value("-");
    private readonly TextBlock _truePeak = Ui.Value("-");
    private readonly TextBlock _lufsM = Ui.Value("-");
    private readonly TextBlock _lufsS = Ui.Value("-");
    private readonly TextBlock _gr = Ui.Value("-");
    private readonly StackPanel _log = new() { Spacing = 0 };
    private readonly TextBlock _trim = Ui.Value("0.0 dB");
    private readonly ToneToggle _auto = new();
    private readonly SegmentedControl _speed = new() { Segments = "Slow,Normal,Fast" };
    private readonly ToneSlider _ceiling = new() { Minimum = -6, Maximum = 0, StepFrequency = 0.1 };
    private readonly TextBlock _ceilingValue = Ui.Value("");
    private DispatcherQueueTimer? _timer;
    private int _logCount = -1;
    private bool _updating;

    private static Rectangle MakeMeter() =>
        new() { Width = 14, Height = 0, VerticalAlignment = VerticalAlignment.Bottom, RadiusX = 2, RadiusY = 2, Fill = ToneBrushes.Get("ToneTextBrush") };

    public MonitorPage()
    {
        InitializeComponent();

        var bars = new Grid { Height = SpecHeight, ColumnSpacing = 8 };
        for (int i = 0; i < _bars.Length; i++)
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _bars[i] = new Rectangle { Height = 4, VerticalAlignment = VerticalAlignment.Bottom, RadiusX = 1, RadiusY = 1, Fill = ToneBrushes.Get("ToneTextSecondaryBrush") };
            Grid.SetColumn(_bars[i], i);
            bars.Children.Add(_bars[i]);
        }
        var zero = new Border { VerticalAlignment = VerticalAlignment.Top, BorderBrush = ToneBrushes.Get("ToneStrongBorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetColumnSpan(zero, _bars.Length);
        bars.Children.Add(zero);

        Grid Meter(Rectangle fill, string label)
        {
            var g = new Grid { RowSpacing = 6 };
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(MeterHeight) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(new Rectangle { Width = 14, Fill = ToneBrushes.Get("ToneLine3Brush"), RadiusX = 2, RadiusY = 2 });
            g.Children.Add(fill);
            var t = Ui.Label(label);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(t, 1);
            g.Children.Add(t);
            return g;
        }

        var meters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { Meter(_left, "L"), Meter(_right, "R") } };
        var meterInfo = new StackPanel
        {
            Spacing = 6,
            MinWidth = 220,
            VerticalAlignment = VerticalAlignment.Bottom,
            Children =
            {
                Ui.Row("Peak", _peak, "ToneLabelText"),
                Ui.Row("True peak", _truePeak, "ToneLabelText"),
                Ui.Row("Momentary", _lufsM, "ToneLabelText"),
                Ui.Row("Short-term", _lufsS, "ToneLabelText"),
                Ui.Row("Limiter", _gr, "ToneLabelText"),
            },
        };
        var meterRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 32, Children = { meters, meterInfo } };

        Shell.MainContent = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Spacing = 16,
                Padding = new Thickness(0, 0, 12, 0),
                Children =
                {
                    Ui.TitledCard("Spectrum", bars, Ui.Label("0 dBFS")),
                    Ui.TitledCard("Levels", meterRow),
                    Ui.TitledCard("Clip log", _log),
                },
            },
        };

        _auto.Toggled += (_, _) =>
        {
            if (_updating)
            {
                return;
            }
            Settings.Current.AutoHeadroom = _auto.IsOn;
            if (!_auto.IsOn)
            {
                Headroom.SetTrim(0);
            }
            Settings.Save();
        };
        _speed.SelectionChanged += (_, _) =>
        {
            if (!_updating)
            {
                Settings.Current.LearningSpeed = _speed.SelectedIndex;
                Settings.Save();
            }
        };
        _ceiling.ValueChanged += (_, e) =>
        {
            if (_updating)
            {
                return;
            }
            Settings.Current.LimiterCeiling = (float)e.NewValue;
            _ceilingValue.Text = $"{e.NewValue:0.0} dB";
            Settings.Save();
        };
        var reset = Ui.Secondary("Reset trims and log", (_, _) => Headroom.Reset());
        reset.HorizontalAlignment = HorizontalAlignment.Stretch;
        Shell.DetailsContent = new StackPanel
        {
            Spacing = 18,
            Padding = new Thickness(6, 18, 4, 4),
            Children =
            {
                Ui.Section("Auto-headroom", Ui.Row("Auto-headroom", _auto), Ui.Row("Current trim", _trim)),
                Ui.Divider(),
                Ui.Section("Learning speed", _speed),
                Ui.Section("Ceiling", Ui.SliderRow("Ceiling", _ceiling, _ceilingValue)),
                Ui.Divider(),
                reset,
            },
        };

        Loaded += (_, _) =>
        {
            Refresh();
            _timer = DispatcherQueue.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(50);
            _timer.Tick += OnTick;
            _timer.Start();
        };
        Unloaded += (_, _) => _timer?.Stop();
    }

    public void Refresh()
    {
        Shell.Qualifier = OutputState.Active is { } a ? OutputState.ShortName(a) : "No output";
        _updating = true;
        _auto.IsOn = Settings.Current.AutoHeadroom;
        _speed.SelectedIndex = Math.Clamp(Settings.Current.LearningSpeed, 0, 2);
        _ceiling.Value = Settings.Current.LimiterCeiling;
        _ceilingValue.Text = $"{Settings.Current.LimiterCeiling:0.0} dB";
        _updating = false;
    }

    private void OnTick(DispatcherQueueTimer sender, object args)
    {
        Span<float> values = stackalloc float[ToneEngine.SpectrumBands];
        bool live = ToneEngine.IsAvailable && ToneEngine.TryGetSpectrum(values);
        for (int i = 0; i < _bars.Length; i++)
        {
            float target = live ? Math.Clamp(values[i], 0f, 1f) : 0f;
            _levels[i] = target > _levels[i] ? target : _levels[i] * 0.85f + target * 0.15f;
            _bars[i].Height = Math.Max(4, _levels[i] * SpecHeight);
            _bars[i].Fill = ToneBrushes.Get(_levels[i] >= 0.98f ? "ToneClippingBrush" : "ToneTextSecondaryBrush");
        }
        _left.Height = MeterHeight * Math.Clamp(Headroom.PeakLeft, 0, 1);
        _right.Height = MeterHeight * Math.Clamp(Headroom.PeakRight, 0, 1);
        bool hot = Headroom.HoldDb >= Settings.Current.LimiterCeiling;
        _left.Fill = _right.Fill = ToneBrushes.Get(hot ? "ToneClippingBrush" : "ToneTextBrush");
        _peak.Text = Headroom.HoldDb <= -95 ? "-∞ dBFS" : $"{Headroom.HoldDb:0.0} dBFS";
        _truePeak.Text = Headroom.TruePeakDb <= -95 ? "-∞ dBTP" : $"{Headroom.TruePeakDb:0.0} dBTP";
        _lufsM.Text = Headroom.LufsMomentary <= -69 ? "—" : $"{Headroom.LufsMomentary:0.0} LUFS";
        _lufsS.Text = Headroom.LufsShort <= -69 ? "—" : $"{Headroom.LufsShort:0.0} LUFS";
        _gr.Text = $"-{Headroom.LimiterReductionDb:0.0} dB";
        _trim.Text = $"{Headroom.TrimDb:0.0} dB";
        if (Headroom.Log.Count != _logCount)
        {
            _logCount = Headroom.Log.Count;
            _log.Children.Clear();
            foreach (var e in Headroom.Log.Take(30))
            {
                var r = Ui.Row($"{e.Time:HH:mm:ss} · {e.Output} · {e.Band} · {e.PeakDb:+0.0;-0.0} dB", Ui.Label(e.Action));
                r.Padding = new Thickness(0, 4, 0, 4);
                _log.Children.Add(r);
            }
            if (_logCount == 0)
            {
                _log.Children.Add(Ui.Label("No clipping"));
            }
        }
    }
}
