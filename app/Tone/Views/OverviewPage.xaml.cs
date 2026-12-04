using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Tone.Controls;
using Tone.Diagnostics;
using Tone.Engine;

namespace Tone.Views;

public sealed partial class OverviewPage : Page, IEngineAware
{
    private const double SpectrumHeight = 64;

    private readonly Rectangle[] _bars = new Rectangle[ToneEngine.SpectrumBands];
    private readonly float[] _levels = new float[ToneEngine.SpectrumBands];
    private DispatcherQueueTimer? _timer;
    private bool _updatingOutputs;
    private int _tickCount;

    // Effect order matches DfxDsp::Effect.
    private static readonly string[] EffectNames = ["Fidelity", "Ambience", "Surround", "Dynamic Boost", "Bass"];
    private readonly List<EffectRow> _effects = [];

    private sealed class EffectRow
    {
        public required string Name { get; init; }
        public required ToneToggle Toggle { get; init; }
        public required ToneSlider Slider { get; init; }
        public required TextBlock ValueText { get; init; }
        public float LastOnValue { get; set; } = 5f;
        public bool Updating { get; set; }
    }

    // Raised when an effect is switched on or off, so the signal chain can refresh.
    private event Action? ChainChanged;

    private TextBlock? _sessionPower;
    private TextBlock? _sessionOutput;
    private StackPanel? _chainHost;

    public OverviewPage()
    {
        InitializeComponent();
        BuildSpectrum();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private bool _tickFaulted;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Log.Info("Overview loaded");
        Refresh();
    }

    /// <summary>Builds or rebuilds the page from the engine. Safe to call at any time; it never throws.</summary>
    public void Refresh()
    {
        try
        {
            if (!ToneEngine.IsAvailable)
            {
                _timer?.Stop();
                _timer = null;
                MainPanel.Opacity = 0.5;
                MainPanel.IsHitTestVisible = false;
                OutputName.Text = "Engine unavailable";
                OutputKind.Text = string.Empty;
                OutputPicker.IsEnabled = false;
                return;
            }

            MainPanel.Opacity = 1;
            MainPanel.IsHitTestVisible = true;
            OutputPicker.IsEnabled = true;
            _tickFaulted = false;

            Guard("outputs", RefreshOutputs);
            Guard("effects", BuildEffects);
            Guard("equalizer", BuildEqualizer);
            Guard("details", BuildDetails);

            if (_timer is null)
            {
                _timer = DispatcherQueue.CreateTimer();
                _timer.Interval = TimeSpan.FromMilliseconds(50);
                _timer.Tick += OnSpectrumTick;
                _timer.Start();
            }
        }
        catch (Exception ex)
        {
            Log.Error("OverviewPage.Refresh", ex);
        }
    }

    private void Guard(string section, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error($"Overview {section}", ex);
            ShowStatus($"{section}: {ex.Message}");
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _timer?.Stop();
        _timer = null;
    }

    // Output card

    private void RefreshOutputs()
    {
        if (!ToneEngine.IsAvailable)
        {
            return;
        }
        try
        {
            var connected = ToneEngine.GetDevices().Where(d => d.IsConnected && !d.IsExcluded).ToList();
            _updatingOutputs = true;
            OutputPicker.ItemsSource = connected;
            var current = connected.FirstOrDefault(d => d.IsOutput) ?? connected.FirstOrDefault(d => d.IsDefault);
            OutputPicker.SelectedItem = current;
            ShowOutput(current);
            OutputStatus.Visibility = Visibility.Collapsed;
        }
        catch (ToneEngineException ex)
        {
            ShowStatus(ex.Message);
        }
        finally
        {
            _updatingOutputs = false;
        }
    }

    private void ShowOutput(DeviceInfo? device)
    {
        OutputName.Text = device?.Name ?? "No output";
        OutputKind.Text = device?.FormFactor ?? string.Empty;
        OutputNode.IsActive = device?.IsOutput == true;
    }

    private void OnOutputChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingOutputs || OutputPicker.SelectedItem is not DeviceInfo device)
        {
            return;
        }
        try
        {
            ToneEngine.SetOutput(device.Id);
            ShowOutput(device);
            OutputStatus.Visibility = Visibility.Collapsed;
        }
        catch (ToneEngineException ex)
        {
            ShowStatus(ex.Message);
            RefreshOutputs();
        }
    }

    private void ShowStatus(string message)
    {
        OutputStatus.Text = message;
        OutputStatus.Visibility = Visibility.Visible;
    }

    // Spectrum

    private void BuildSpectrum()
    {
        for (int i = 0; i < _bars.Length; i++)
        {
            _bars[i] = new Rectangle
            {
                Width = 8,
                Height = 2,
                RadiusX = 2,
                RadiusY = 2,
                VerticalAlignment = VerticalAlignment.Bottom,
                Fill = ToneBrushes.Get("ToneTextSecondaryBrush"),
            };
            SpectrumHost.Children.Add(_bars[i]);
        }
    }

    private void OnSpectrumTick(DispatcherQueueTimer sender, object args)
    {
        if (!ToneEngine.IsAvailable || _tickFaulted)
        {
            return;
        }
        try
        {
            if (++_tickCount % 20 == 0)
            {
                RefreshSession();
            }
            if (!ToneEngine.TryGetSpectrum(_levels))
            {
                return;
            }
            for (int i = 0; i < _bars.Length; i++)
            {
                double level = Math.Clamp(_levels[i], 0f, 1f);
                _bars[i].Height = Math.Max(2, level * SpectrumHeight);
                _bars[i].Fill = ToneBrushes.Get(level >= 0.98 ? "ToneClippingBrush" : "ToneTextSecondaryBrush");
            }
        }
        catch (Exception ex)
        {
            _tickFaulted = true;
            Log.Error("Spectrum tick (polling stopped)", ex);
        }
    }
}

// Effects
public sealed partial class OverviewPage
{
    private void BuildEffects()
    {
        if (!ToneEngine.IsAvailable)
        {
            return;
        }
        _effects.Clear();
        var cards = new List<UIElement>();
        for (int i = 0; i < EffectNames.Length; i++)
        {
            int index = i;
            var toggle = new ToneToggle();
            var slider = new ToneSlider { Minimum = 0, Maximum = 10, StepFrequency = 0.1 };
            var valueText = new TextBlock
            {
                Style = ToneStyles.Get("ToneValueText"),
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            var row = new EffectRow { Name = EffectNames[i], Toggle = toggle, Slider = slider, ValueText = valueText };
            _effects.Add(row);

            float value = 0;
            try
            {
                value = ToneEngine.GetEffect(index);
            }
            catch (ToneEngineException)
            {
            }
            ApplyEffectToRow(row, value);

            slider.ValueChanged += (_, e) => OnEffectSliderChanged(index, (float)Math.Round(e.NewValue, 1));
            toggle.Toggled += (_, _) => OnEffectToggled(index);

            var body = new StackPanel { Spacing = 4 };
            body.Children.Add(slider);
            body.Children.Add(valueText);
            cards.Add(new Card { Title = EffectNames[i], HeaderContent = toggle, CardContent = body });
        }
        EffectsHost.ItemsSource = cards;
    }

    private void ApplyEffectToRow(EffectRow row, float value)
    {
        row.Updating = true;
        row.Slider.Value = value;
        row.Toggle.IsOn = value > 0;
        row.ValueText.Text = value.ToString("0.0");
        if (value > 0)
        {
            row.LastOnValue = value;
        }
        row.Updating = false;
    }

    private void OnEffectSliderChanged(int index, float value)
    {
        var row = _effects[index];
        if (row.Updating)
        {
            return;
        }
        try
        {
            ToneEngine.SetEffect(index, value);
            bool wasOn = row.Toggle.IsOn;
            ApplyEffectToRow(row, value);
            if (wasOn != row.Toggle.IsOn)
            {
                ChainChanged?.Invoke();
            }
        }
        catch (ToneEngineException ex)
        {
            ShowStatus(ex.Message);
        }
    }

    // The engine has no per-effect switch: off is a value of 0, and on restores the last value.
    private void OnEffectToggled(int index)
    {
        var row = _effects[index];
        if (row.Updating)
        {
            return;
        }
        float target = row.Toggle.IsOn ? row.LastOnValue : 0f;
        try
        {
            ToneEngine.SetEffect(index, target);
            float last = row.LastOnValue;
            ApplyEffectToRow(row, target);
            row.LastOnValue = last;
            ChainChanged?.Invoke();
        }
        catch (ToneEngineException ex)
        {
            ShowStatus(ex.Message);
            ApplyEffectToRow(row, row.Slider.Value > 0 ? (float)row.Slider.Value : 0f);
        }
    }
}

// Equalizer
public sealed partial class OverviewPage
{
    private const double MinGain = -12;
    private const double MaxGain = 12;
    private static readonly int[] BandCounts = [5, 10, 15, 20, 31];
    private const int CurveCustom = 3;

    private readonly List<ToneSlider> _bandSliders = [];
    private bool _updatingEq;

    private void BuildEqualizer()
    {
        if (!ToneEngine.IsAvailable)
        {
            return;
        }
        try
        {
            _updatingEq = true;
            BandCountPicker.ItemsSource = BandCounts;
            BandCountPicker.SelectedIndex = Array.IndexOf(BandCounts, ToneEngine.GetEqBandCount());
            RebuildBands();
        }
        catch (ToneEngineException ex)
        {
            ShowStatus(ex.Message);
        }
        finally
        {
            _updatingEq = false;
        }
    }

    private void RebuildBands()
    {
        BandsHost.Children.Clear();
        BandsHost.ColumnDefinitions.Clear();
        _bandSliders.Clear();

        int count = ToneEngine.GetEqBandCount();
        bool flat = true;
        for (int i = 0; i < count; i++)
        {
            int band = i;
            float gain = ToneEngine.GetEqBandGain(band);
            flat &= Math.Abs(gain) < 0.05f;

            var slider = new ToneSlider
            {
                Orientation = Orientation.Vertical,
                Minimum = MinGain,
                Maximum = MaxGain,
                StepFrequency = 0.5,
                Value = gain,
                Height = 140,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            slider.ValueChanged += (_, e) => OnBandChanged(band, (float)e.NewValue);
            _bandSliders.Add(slider);

            var label = new TextBlock
            {
                Style = ToneStyles.Get("ToneLabelText"),
                Text = FormatFrequency(ToneEngine.GetEqBandFrequency(band)),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var column = new StackPanel { Spacing = 6 };
            column.Children.Add(slider);
            column.Children.Add(label);

            BandsHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(column, i);
            BandsHost.Children.Add(column);
        }
        CurveSelector.SelectedIndex = flat ? 0 : CurveCustom;
    }

    private static string FormatFrequency(float hz) =>
        hz >= 1000 ? (hz / 1000).ToString("0.#") + "k" : ((int)Math.Round(hz)).ToString();

    private void OnBandChanged(int band, float gain)
    {
        if (_updatingEq)
        {
            return;
        }
        try
        {
            ToneEngine.SetEqBandGain(band, gain);
            CurveSelector.SelectedIndex = CurveCustom;
        }
        catch (ToneEngineException ex)
        {
            ShowStatus(ex.Message);
        }
    }

    private void OnBandCountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingEq || BandCountPicker.SelectedIndex < 0)
        {
            return;
        }
        int count = BandCounts[BandCountPicker.SelectedIndex];
        try
        {
            _updatingEq = true;
            ToneEngine.SetEqBandCount(count);
            RebuildBands();
        }
        catch (ToneEngineException ex)
        {
            ShowStatus(ex.Message);
        }
        finally
        {
            _updatingEq = false;
        }
    }

    // Flat, V and U set band gains locally; Custom leaves them as they are.
    private void OnCurveChanged(object? sender, EventArgs e)
    {
        int curve = CurveSelector.SelectedIndex;
        if (curve >= CurveCustom || _bandSliders.Count == 0)
        {
            return;
        }
        try
        {
            _updatingEq = true;
            int n = _bandSliders.Count;
            for (int i = 0; i < n; i++)
            {
                double t = n > 1 ? Math.Abs(2.0 * i / (n - 1) - 1) : 0; // 1 at the ends, 0 in the middle
                double gain = curve switch
                {
                    1 => -6 + 12 * t,         // V: straight ramp, ends boosted
                    2 => -6 + 12 * t * t,     // U: rounder bottom
                    _ => 0,                   // Flat
                };
                gain = Math.Round(Math.Clamp(gain, MinGain, MaxGain) * 2) / 2;
                ToneEngine.SetEqBandGain(i, (float)gain);
                _bandSliders[i].Value = gain;
            }
        }
        catch (ToneEngineException ex)
        {
            ShowStatus(ex.Message);
        }
        finally
        {
            _updatingEq = false;
        }
    }
}

// Details column: session and signal chain
public sealed partial class OverviewPage
{
    private TextBlock MakeText(string styleKey, string text) =>
        new() { Style = ToneStyles.Get(styleKey), Text = text, TextTrimming = TextTrimming.CharacterEllipsis };

    private void BuildDetails()
    {
        var session = new StackPanel { Spacing = 6 };
        session.Children.Add(MakeText("ToneLabelText", "Name"));
        session.Children.Add(MakeText("ToneValueText", "Tone session"));
        session.Children.Add(MakeText("ToneLabelText", "Processing"));
        _sessionPower = MakeText("ToneValueText", "Off");
        session.Children.Add(_sessionPower);
        session.Children.Add(MakeText("ToneLabelText", "Output"));
        _sessionOutput = MakeText("ToneValueText", "None");
        session.Children.Add(_sessionOutput);

        _chainHost = new StackPanel { Spacing = 6 };

        DetailsPanel.Children.Clear();
        DetailsPanel.Children.Add(new Card { Title = "Session", CardContent = session });
        DetailsPanel.Children.Add(new Card { Title = "Signal chain", CardContent = _chainHost });

        ChainChanged -= RebuildChain;
        ChainChanged += RebuildChain;
        RebuildChain();
        RefreshSession();
    }

    private void RefreshSession()
    {
        if (_sessionPower is null || _sessionOutput is null)
        {
            return;
        }
        try
        {
            _sessionPower.Text = ToneEngine.GetPower() ? "On" : "Off";
        }
        catch (Exception)
        {
            _sessionPower.Text = "Unknown";
        }
        _sessionOutput.Text = OutputName.Text;
    }

    // Active effects in engine order, then the equalizer, then the output.
    private void RebuildChain()
    {
        if (_chainHost is null)
        {
            return;
        }
        _chainHost.Children.Clear();
        int step = 1;
        foreach (var effect in _effects.Where(e => e.Toggle.IsOn))
        {
            _chainHost.Children.Add(MakeText("ToneBodyText", $"{step++}  {effect.Name}"));
        }
        _chainHost.Children.Add(MakeText("ToneBodyText", $"{step++}  Equalizer"));
        _chainHost.Children.Add(MakeText("ToneBodyText", $"{step}  Output"));
    }
}
