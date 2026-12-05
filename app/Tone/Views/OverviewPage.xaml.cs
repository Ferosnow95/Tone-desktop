using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Tone.Audio;
using Tone.Controls;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Services;

namespace Tone.Views;

/// <summary>Overview of the output selected in the Outputs column: volume, spectrum and signal chain.</summary>
public sealed partial class OverviewPage : Page, IEngineAware
{
    private const double SpectrumHeight = 72;
    private readonly Rectangle[] _bars = new Rectangle[ToneEngine.SpectrumBands];
    private readonly float[] _levels = new float[ToneEngine.SpectrumBands];
    private DispatcherQueueTimer? _timer;
    private bool _updating;

    private readonly DeviceNode _node = new() { ShowRing = true };
    private readonly TextBlock _name = Ui.Title("");
    private readonly TextBlock _meta = Ui.Label("");
    private readonly TextBlock _readout = Ui.Text("", "ToneTitleText");
    private readonly ToneSlider _volume = new() { Minimum = 0, Maximum = 100, StepFrequency = 1 };
    private readonly ToneToggle _mute = new();
    private readonly Button _play;
    private readonly StackPanel _chain = new() { Spacing = 0 };
    private readonly TextBlock _sessionPower = Ui.Value("");
    private readonly TextBlock _sessionOutput = Ui.Value("");
    private readonly TextBlock _sessionMode = Ui.Value("");
    private readonly StackPanel _recent = new() { Spacing = 8 };

    public OverviewPage()
    {
        InitializeComponent();
        _play = Ui.Secondary("Play here", (_, _) =>
        {
            if (OutputState.SelectedId is { } id)
            {
                OutputState.Play(id);
            }
        });
        Build();
        Loaded += (_, _) =>
        {
            OutputState.SelectionChanged += Refresh;
            OutputState.DevicesChanged += Refresh;
            OutputState.ProfileChanged += Refresh;
            Refresh();
            _timer = DispatcherQueue.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(50);
            _timer.Tick += OnTick;
            _timer.Start();
        };
        Unloaded += (_, _) =>
        {
            OutputState.SelectionChanged -= Refresh;
            OutputState.DevicesChanged -= Refresh;
            OutputState.ProfileChanged -= Refresh;
            _timer?.Stop();
        };
    }

    private void Build()
    {
        // Output card: node, name, playing state, big volume readout with slider and mute.
        var head = new Grid { ColumnSpacing = 14 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(_node);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _name, _meta } };
        Grid.SetColumn(names, 1);
        head.Children.Add(names);
        Grid.SetColumn(_play, 2);
        head.Children.Add(_play);

        var volumeRow = new Grid { ColumnSpacing = 16 };
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _readout.FontSize = 40;
        _readout.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
        volumeRow.Children.Add(_readout);
        _volume.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_volume, 1);
        volumeRow.Children.Add(_volume);
        var muteRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { Ui.Label("Mute"), _mute } };
        Grid.SetColumn(muteRow, 2);
        volumeRow.Children.Add(muteRow);

        _volume.ValueChanged += (_, e) =>
        {
            if (_updating || OutputState.SelectedId is not { } id)
            {
                return;
            }
            CoreAudio.SetVolume(id, (int)e.NewValue);
            _readout.Text = ((int)e.NewValue).ToString();
        };
        _mute.Toggled += (_, _) =>
        {
            if (!_updating && OutputState.SelectedId is { } id)
            {
                CoreAudio.SetMute(id, _mute.IsOn);
            }
        };

        var output = Ui.Card(new StackPanel { Spacing = 16, Children = { head, volumeRow } });

        // Spectrum: 10 solid bars; anything at the limit turns red.
        var bars = new Grid { Height = SpectrumHeight, ColumnSpacing = 8 };
        for (int i = 0; i < _bars.Length; i++)
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _bars[i] = new Rectangle { Height = 4, VerticalAlignment = VerticalAlignment.Bottom, RadiusX = 1, RadiusY = 1, Fill = ToneBrushes.Get("ToneTextSecondaryBrush") };
            Grid.SetColumn(_bars[i], i);
            bars.Children.Add(_bars[i]);
        }
        var limit = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, BorderBrush = ToneBrushes.Get("ToneStrongBorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetColumnSpan(limit, _bars.Length);
        bars.Children.Add(limit);
        var spectrum = Ui.TitledCard("Spectrum", bars, Ui.Label("0 dBFS"));

        var chain = Ui.TitledCard("Signal chain", _chain);

        Shell.MainContent = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Spacing = 16, Padding = new Thickness(0, 0, 12, 0), Children = { output, spectrum, chain } },
        };

        Shell.DetailsContent = new StackPanel
        {
            Spacing = 18,
            Padding = new Thickness(6, 18, 4, 4),
            Children =
            {
                Ui.Section("Session", Ui.Row("Processing", _sessionPower), Ui.Row("Playing", _sessionOutput), Ui.Row("Mode", _sessionMode)),
                Ui.Divider(),
                Ui.Section("Recent switch", _recent),
            },
        };
    }

    public void Refresh()
    {
        try
        {
            var d = OutputState.Selected;
            Shell.Qualifier = d != null ? OutputState.ShortName(d) : "No output";
            _updating = true;
            if (d != null)
            {
                _name.Text = OutputState.ShortName(d);
                _meta.Text = OutputState.Meta(d);
                _node.Glyph = OutputState.Glyph(d);
                _node.IsActive = d.IsOutput;
                int volume = CoreAudio.GetVolume(d.Id) ?? 0;
                _node.Volume = volume / 100.0;
                _volume.Value = volume;
                _readout.Text = volume.ToString();
                _mute.IsOn = CoreAudio.GetMute(d.Id);
                _play.Visibility = d.IsOutput || d.IsExcluded ? Visibility.Collapsed : Visibility.Visible;
            }
            _updating = false;

            BuildChain();

            bool power = ToneEngine.IsAvailable && Settings.Current.Power;
            _sessionPower.Text = power ? "On" : "Off";
            _sessionOutput.Text = OutputState.Active is { } a ? OutputState.ShortName(a) : "None";
            _sessionMode.Text = Settings.Current.Mode;

            _recent.Children.Clear();
            if (OutputState.PreviousActiveId is { } prev && OutputState.LastSwitch is { } when)
            {
                string now = OutputState.ActiveId is { } act ? OutputState.NameOf(act) : "none";
                _recent.Children.Add(Ui.Text(OutputState.NameOf(prev) + " \u2192 " + now));
                _recent.Children.Add(Ui.Label(when.ToString("t")));
                if (OutputState.Outputs.Any(o => o.Id == prev && !o.IsExcluded))
                {
                    _recent.Children.Add(Ui.Secondary("Undo", (_, _) => OutputState.Play(prev)));
                }
            }
            else
            {
                _recent.Children.Add(Ui.Label("No switches yet"));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Overview refresh", ex);
        }
    }

    private void BuildChain()
    {
        _chain.Children.Clear();
        var p = OutputState.EffectiveProfile(OutputState.SelectedId);
        var stored = OutputState.StoredProfile(OutputState.SelectedId);
        string[] names = ["Fidelity", "Ambience", "Surround", "Dynamic Boost", "Bass"];
        var rows = new List<(string, string)> { ("Effects", stored.LinkGlobal ? "Global" : "Custom") };
        if (p.Preset != null)
        {
            rows.Add(("Preset", p.Preset));
        }
        if (p.AutoEqOn && p.AutoEqName != null)
        {
            rows.Add(("AutoEQ", p.AutoEqName));
        }
        rows.Add(("Equalizer", $"{p.Curve} · {p.BandCount} bands"));
        for (int i = 0; i < names.Length; i++)
        {
            if (p.EffectOn[i])
            {
                rows.Add((names[i], p.Effects[i].ToString("0.0")));
            }
        }
        rows.Add(("Output", OutputState.Selected is { } d ? OutputState.ShortName(d) : "None"));
        foreach (var (n, v) in rows)
        {
            var r = Ui.Row(n, Ui.Value(v));
            r.Padding = new Thickness(0, 4, 0, 4);
            _chain.Children.Add(r);
        }
    }

    private void OnTick(DispatcherQueueTimer sender, object args)
    {
        Span<float> values = stackalloc float[ToneEngine.SpectrumBands];
        bool live = ToneEngine.IsAvailable && OutputState.Selected is { IsOutput: true } && ToneEngine.TryGetSpectrum(values);
        for (int i = 0; i < _bars.Length; i++)
        {
            float target = live ? Math.Clamp(values[i], 0f, 1f) : 0f;
            _levels[i] = target > _levels[i] ? target : _levels[i] * 0.85f + target * 0.15f;
            _bars[i].Height = Math.Max(4, _levels[i] * SpectrumHeight);
            _bars[i].Fill = ToneBrushes.Get(_levels[i] >= 0.98f ? "ToneClippingBrush" : "ToneTextSecondaryBrush");
        }
    }
}
