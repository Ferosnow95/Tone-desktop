using Microsoft.UI.Xaml;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Services;

namespace Tone;

public partial class App : Application
{
    private MainWindow? _window;

    public static MainWindow? Main { get; private set; }

    /// <summary>The page or dialog asked for with <c>--demo</c>; null in normal use.</summary>
    public static string? DemoPage { get; } = Argument("--demo");
    public static bool Demo => DemoPage != null;

    private static string? Argument(string name)
    {
        var args = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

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
        if (!Demo && IsSecondInstance())
        {
            Log.Info("Tone is already running; asked it to show its window");
            Exit();
            return;
        }
        if (DemoPage is { } page)
        {
            LaunchDemo(page);
            return;
        }
        // before anything can save over the old settings
        Migrate();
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

    private static void Migrate()
    {
        try
        {
            var endpoints = (Audio.Endpoints.Enumerate(false) ?? []).Select(e => (e.Id, e.Name)).ToList();
            foreach (var line in Core.Migration.Run(Settings.Folder, Services.SessionHost.UserFolder, endpoints))
            {
                Log.Info("Migration: " + line);
                Core.ReassertLog.Add("migration", null, null, line);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Migrate 0.2 settings", ex);
        }
    }

    private void LaunchDemo(string page)
    {
        Services.Demo.Prepare();
        _window = new MainWindow();
        Main = _window;
        var size = (Argument("--size") ?? "1440x900").Split('x');
        _window.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(0, 0, int.Parse(size[0]), int.Parse(size[1])));
        _window.Activate();
        Services.Demo.Load(_window, page);
    }
}
