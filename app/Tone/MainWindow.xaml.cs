using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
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

        if (!ToneEngine.IsAvailable)
        {
            EngineBar.Message = ToneEngine.UnavailableReason;
            EngineBar.IsOpen = true;
            PowerItem.IsEnabled = false;
        }

        Select(OverviewItem);
    }

    private void OnPowerClick(object sender, RoutedEventArgs e)
    {
        bool on = PowerItem.IsChecked == true;
        try
        {
            ToneEngine.SetPower(on);
        }
        catch (ToneEngineException ex)
        {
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
