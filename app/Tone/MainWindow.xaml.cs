using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Views;

namespace Tone;

public sealed partial class MainWindow : Window
{
    private readonly List<(ToggleButton Item, Type Page)> _sections;

    public MainWindow()
    {
        InitializeComponent();
        SystemBackdrop = new TintedMicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        _sections =
        [
            (OverviewItem, typeof(OverviewPage)),
            (SourcesItem, typeof(SourcesPage)),
            (EffectsItem, typeof(EffectsPage)),
            (PresetsItem, typeof(PresetsPage)),
            (MonitorItem, typeof(MonitorPage)),
            (SettingsItem, typeof(SettingsPage)),
        ];

        EngineBar.Message = "Starting audio engine\u2026";
        EngineBar.Severity = InfoBarSeverity.Informational;
        EngineBar.IsOpen = true;
        PowerItem.IsEnabled = false;

        Select(OverviewItem);
    }

    private static readonly TimeSpan EngineTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Starts the native engine off the UI thread so a slow or stuck start cannot freeze the window.</summary>
    public void StartEngine(bool skip)
    {
        if (skip)
        {
            Log.Info("--no-engine given: engine start skipped");
            ToneEngine.MarkSkipped("The engine was disabled with --no-engine.");
            OnEngineStateChanged();
            return;
        }

        Log.Info("Engine init starting");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var init = Task.Run(() =>
        {
            ToneEngine.Initialize();
            return 0;
        });

        _ = Task.Run(async () =>
        {
            bool finished = await Task.WhenAny(init, Task.Delay(EngineTimeout)) == init;
            if (finished && init.IsFaulted)
            {
                Log.Error("Engine init", init.Exception!.GetBaseException());
                ToneEngine.MarkFailed("The engine failed to start: " + init.Exception.GetBaseException().Message);
            }
            else if (!finished)
            {
                Log.Info($"Engine init timed out after {watch.ElapsedMilliseconds} ms");
                ToneEngine.MarkFailed("Audio engine did not start (timed out).");
            }
            else
            {
                Log.Info($"Engine init finished in {watch.ElapsedMilliseconds} ms: available={ToneEngine.IsAvailable}, reason={ToneEngine.UnavailableReason}");
            }
            if (!DispatcherQueue.TryEnqueue(OnEngineStateChanged))
            {
                Log.Info("Could not marshal engine state to the UI thread");
            }
        });
    }

    /// <summary>Updates the InfoBar and power toggle, and asks the current page to refresh.</summary>
    public void OnEngineStateChanged()
    {
        try
        {
            if (ToneEngine.IsAvailable)
            {
                EngineBar.IsOpen = false;
                PowerItem.IsEnabled = true;
                if (!_engineConfigured)
                {
                    _engineConfigured = true;
                    StartProcessing();
                }
            }
            else
            {
                EngineBar.Message = ToneEngine.UnavailableReason;
                EngineBar.Severity = InfoBarSeverity.Warning;
                EngineBar.IsOpen = true;
                PowerItem.IsEnabled = false;
            }
            (ContentFrame.Content as IEngineAware)?.Refresh();
        }
        catch (Exception ex)
        {
            Log.Error("OnEngineStateChanged", ex);
        }
    }

    private bool _engineConfigured;

    // Like FxSound on launch: turn processing on and route to the preferred output, which makes the
    // FxSound virtual device the Windows default so system audio flows through the engine.
    private void StartProcessing()
    {
        try
        {
            ToneEngine.SetPower(true);
            PowerItem.IsChecked = true;
            ToneEngine.SelectPreferredOutput();
            Log.Info("Processing on, preferred output selected");
        }
        catch (Exception ex) when (ex is ToneEngineException or DllNotFoundException)
        {
            Log.Error("Start processing", ex);
        }
    }

    private void OnPowerClick(object sender, RoutedEventArgs e)
    {
        bool on = PowerItem.IsChecked == true;
        try
        {
            ToneEngine.SetPower(on);
        }
        catch (Exception ex) when (ex is ToneEngineException or DllNotFoundException)
        {
            Log.Error("Set power", ex);
            PowerItem.IsChecked = !on;
            EngineBar.Message = ex.Message;
            EngineBar.IsOpen = true;
        }
    }

    private void OnRailItemClick(object sender, RoutedEventArgs e)
    {
        Select((ToggleButton)sender);
    }

    // Rail items behave like radio buttons: exactly one section is selected.
    private void Select(ToggleButton selected)
    {
        foreach (var (item, page) in _sections)
        {
            item.IsChecked = item == selected;
            if (item == selected && ContentFrame.CurrentSourcePageType != page)
            {
                ContentFrame.Navigate(page);
            }
        }
    }
}
