using Microsoft.UI.Xaml;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Services;

namespace Tone;

public partial class App : Application
{
    private MainWindow? _window;

    public static MainWindow? Main { get; private set; }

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

    /// <summary>One Tone at a time: a second launch asks the first to show its window and exits.</summary>
    public static bool IsSecondInstance() => !SingleInstance.TryClaim();

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled exception", e.Exception);
        e.Handled = true;
        NativeDialog.ShowFailure("Tone hit an unexpected error.", e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (IsSecondInstance())
        {
            Log.Info("Tone is already running; asked it to show its window");
            Exit();
            return;
        }
        try
        {
            _window = new MainWindow();
            Main = _window;
            _window.Closed += (_, _) =>
            {
                Services.SessionHost.Stop();
                ToneEngine.Shutdown();
            };
            Log.Info("Main window created");
            bool minimized = Environment.GetCommandLineArgs().Contains("--minimized") || Settings.Current.StartMinimized;
            if (minimized)
            {
                Log.Info("Started minimized to the tray");
            }
            else
            {
                _window.Activate();
                Log.Info("Main window activated");
            }
            _window.InitializeShell();
            SingleInstance.Listen(() => _window.DispatcherQueue.TryEnqueue(_window.ShowFromTray));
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
