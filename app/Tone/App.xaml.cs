using Microsoft.UI.Xaml;
using Tone.Diagnostics;
using Tone.Engine;

namespace Tone;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        // Handlers first: anything thrown while building the UI must be logged and shown.
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("AppDomain unhandled exception", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        Log.Info($"Tone starting. version={typeof(App).Assembly.GetName().Version}, os={Environment.OSVersion}, " +
                 $"process={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, " +
                 $"args=[{string.Join(' ', Environment.GetCommandLineArgs().Skip(1))}]");

        InitializeComponent();
    }

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled exception", e.Exception);
        e.Handled = true;
        NativeDialog.ShowFailure("Tone hit an unexpected error.", e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new MainWindow();
            _window.Closed += (_, _) => ToneEngine.Shutdown();
            Log.Info("Main window created");
            _window.Activate();
            Log.Info("Main window activated");
        }
        catch (Exception ex)
        {
            Log.Error("OnLaunched", ex);
            NativeDialog.ShowFailure("Tone could not start.", ex);
            return;
        }

        _window.StartEngine(Environment.GetCommandLineArgs().Contains("--no-engine"));
    }
}
