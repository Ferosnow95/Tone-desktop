using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Tone.Controls;
using Tone.Engine;

namespace Tone.Views;

public sealed partial class OverviewPage : Page
{
    private const double SpectrumHeight = 64;

    private readonly Rectangle[] _bars = new Rectangle[ToneEngine.SpectrumBands];
    private readonly float[] _levels = new float[ToneEngine.SpectrumBands];
    private DispatcherQueueTimer? _timer;
    private bool _updatingOutputs;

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

    public OverviewPage()
    {
        InitializeComponent();
        BuildSpectrum();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!ToneEngine.IsAvailable)
        {
            MainPanel.Opacity = 0.5;
            OutputName.Text = "Engine unavailable";
            OutputPicker.IsEnabled = false;
            return;
        }

        RefreshOutputs();
        BuildEffects();

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(50);
        _timer.Tick += OnSpectrumTick;
        _timer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _timer?.Stop();
        _timer = null;
    }

    // Output card

    private void RefreshOutputs()
    {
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
}

// Effects
public sealed partial class OverviewPage
{
    private void BuildEffects()
    {
        _effects.Clear();
        var cards = new List<UIElement>();
        for (int i = 0; i < EffectNames.Length; i++)
        {
            int index = i;
            var toggle = new ToneToggle();
            var slider = new ToneSlider { Minimum = 0, Maximum = 10, StepFrequency = 0.1 };
            var valueText = new TextBlock
            {
                Style = (Style)Application.Current.Resources["ToneValueText"],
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
