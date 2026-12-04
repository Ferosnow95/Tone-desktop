using Microsoft.UI.Xaml;

namespace Tone;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // The app still starts when the engine is missing; MainWindow shows an InfoBar.
        Engine.ToneEngine.Initialize();
        _window = new MainWindow();
        _window.Closed += (_, _) => Engine.ToneEngine.Shutdown();
        _window.Activate();
    }
}
