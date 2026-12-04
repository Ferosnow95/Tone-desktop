using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Tone.Engine;

namespace Tone.Views;

public sealed partial class OverviewPage : Page
{
    private const double SpectrumHeight = 64;

    private readonly Rectangle[] _bars = new Rectangle[ToneEngine.SpectrumBands];
    private readonly float[] _levels = new float[ToneEngine.SpectrumBands];
    private DispatcherQueueTimer? _timer;
    private bool _updatingOutputs;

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
