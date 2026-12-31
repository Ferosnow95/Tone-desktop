using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tone.Controls;
using Tone.Core;
using Grid = Microsoft.UI.Xaml.Controls.Grid;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Services;
using Windows.Storage.Pickers;

namespace Tone.Views;

/// <summary>Meters, the visualizer, what the sound passes through, the event log and the self-check.</summary>
public sealed partial class MonitorPage : Page, IEngineAware
{
    private static readonly string[] MeterNames = ["Input", "Before limiter", "Output"];
    private readonly (ProgressBar Bar, TextBlock Value)[] _meters = new (ProgressBar, TextBlock)[6];
    private readonly TextBlock _limiter = Ui.Value("—");
    private readonly TextBlock _missed = Ui.Value("0");
    private readonly TextBlock _clip = Ui.Value("No");
    private readonly ToneToggle _vizOn = new();
    private readonly Visualizer _viz = new() { Height = 220 };
    private readonly StackPanel _pipeline = new() { Spacing = 2 };
    private readonly StackPanel _log = new() { Spacing = 4 };
    private readonly StackPanel _check = new() { Spacing = 6 };
    private readonly Button _run = Ui.Secondary("Run self-check");
    private readonly StackPanel _details = new() { Spacing = 14, Padding = new Thickness(6, 12, 8, 16) };

    public MonitorPage()
    {
        InitializeComponent();
        Build();
        Loaded += (_, _) =>
        {
            Live.StateChanged += UpdateMeters;
            Live.Changed += OnChanged;
            ReassertLog.Changed += OnLog;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            Live.StateChanged -= UpdateMeters;
            Live.Changed -= OnChanged;
            ReassertLog.Changed -= OnLog;
        };
    }

    private void Build()
    {
        var meters = new StackPanel { Spacing = 10 };
        for (var i = 0; i < 6; i++)
        {
            var bar = new ProgressBar { Minimum = -48, Maximum = 0, Value = -48, Height = 6, VerticalAlignment = VerticalAlignment.Center };
            bar.Foreground = ToneBrushes.Get("ToneTextBrush");
            bar.Background = ToneBrushes.Get("ToneLine3Brush");
            var name = $"{MeterNames[i / 2]} {(i % 2 == 0 ? "L" : "R")}";
            AutomationProperties.SetName(bar, name);
            var value = Ui.Value("—");
            value.TextAlignment = TextAlignment.Right;
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            row.Children.Add(Ui.Text(name));
            Grid.SetColumn(bar, 1);
            row.Children.Add(bar);
            Grid.SetColumn(value, 2);
            row.Children.Add(value);
            meters.Children.Add(row);
            _meters[i] = (bar, value);
        }
        meters.Children.Add(Ui.Divider());
        meters.Children.Add(Ui.Row("Limiter reduction", _limiter));
        meters.Children.Add(Ui.Row("Over full scale", _clip));
        meters.Children.Add(Ui.Row("Missed blocks", _missed));
        var reset = Ui.Secondary("Reset", (_, _) => SessionHost.Session?.ResetMeters());

        AutomationProperties.SetName(_vizOn, "Visualizer");
        _vizOn.Toggled += (_, _) =>
        {
            Settings.Current.Visualizer = _vizOn.IsOn;
            Settings.Save();
            Refresh();
        };

        var export = Ui.Secondary("Export", async (_, _) => await Export());
        var clear = Ui.Secondary("Clear", (_, _) => ReassertLog.Clear());
        _run.Click += async (_, _) => await SelfCheck();

        var logButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { export, clear } };
        var main = new StackPanel
        {
            Spacing = 12,
            Padding = new Thickness(0, 0, 12, 0),
            Children =
            {
                Ui.TitledCard("Meters", meters, reset),
                Ui.TitledCard("Visualizer", _viz, _vizOn),
                Ui.TitledCard("Pipeline", _pipeline),
                Ui.TitledCard("Event log", _log, logButtons),
                Ui.TitledCard("Self-check", _check, _run),
            },
        };
        _check.Children.Add(Note("Play something, then run it: each main effect is compared on and off."));
        Shell.MainContent = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = main };
        Shell.DetailsContent = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _details };
    }

    private static TextBlock Note(string text)
    {
        var t = Ui.Label(text);
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    private void OnChanged(bool rebuild)
    {
        if (rebuild)
        {
            Refresh();
        }
    }

    public void Refresh()
    {
        if (SessionHost.Store == null)
        {
            return;
        }
        Shell.Qualifier = OutputState.Selected is { } d ? OutputState.ShortName(d) : "";
        _vizOn.IsOn = Settings.Current.Visualizer;
        _viz.Visibility = Settings.Current.Visualizer ? Visibility.Visible : Visibility.Collapsed;

        _details.Children.Clear();
        if (Settings.Current.Visualizer)
        {
            var f = new Form();
            GraphOptions.Visualizer(f);
            _details.Children.Add(Ui.Title("Visualizer"));
            _details.Children.Add(f.Panel);
        }
        BuildPipeline();
        BuildLog();
        UpdateMeters();
    }

    private void UpdateMeters()
    {
        var s = Live.SelectedPlays ? Live.State : null;
        for (var i = 0; i < 6; i++)
        {
            var levels = s == null ? null : i / 2 == 0 ? s.Meters.Input : i / 2 == 1 ? s.Meters.BeforeLimiter : s.Meters.Output;
            var db = levels?[i % 2] ?? -120f;
            _meters[i].Bar.Value = Math.Clamp(db, -48, 0);
            _meters[i].Value.Text = db <= -119 ? "—" : Fmt.Db1(db);
        }
        _limiter.Text = s == null ? "—" : Fmt.Db1(-Math.Abs(s.LimiterReductionDb));
        _clip.Text = s is { Meters.ExcessDb: > 0 } ? $"{s.Meters.ExcessDb:0.0} dB" : "No";
        _missed.Text = s?.Meters.Underruns.ToString() ?? "0";
    }

    /// <summary>The card that owns a pipeline stage: group and card id.</summary>
    private static (int Group, string Card)? CardOf(string stage) => stage switch
    {
        "Balance" => (0, "balance"),
        "AutoEQ" => (0, "autoeq"),
        "Param EQ" => (0, "parametric"),
        "Hearing" => (0, "hearing"),
        "V. bass" => (0, "vbass"),
        "DDC" => (0, "ddc"),
        "Target" => (0, "target"),
        "Bass" => (0, "bass"),
        "Loud" => (0, "loudness"),
        "Vol. loud" => (0, "dynloud"),
        "Reverb" or "Studio" => (1, "reverb"),
        "Virtual" => (1, "virtualizer"),
        "Depth" => (1, "depth"),
        "Crossfeed" => (1, "crossfeed"),
        "Widen" => (1, "widen"),
        "Convolver" => (1, "convolver"),
        "Tube" => (2, "tube"),
        "Compander" => (2, "compander"),
        "Ear safety" => (2, "safety"),
        "Limit" => (2, "limiter"),
        "Dynamics" or "Night" => (2, "comp"),
        "Dyn bass" => (2, "dynbass"),
        "Warmth" => (2, "warmth"),
        "EQ" => null,
        _ => (2, "scripts"),
    };

    private void BuildPipeline()
    {
        var p = Live.Profile;
        var headphones = Live.Cls == DeviceClass.Headphones;
        var stages = PipelineStages.Build(p, Settings.Current.Power, true, headphones && Live.AutoEq != null,
            Live.Ddc?.Data ?? p.Tone.Ddc, Live.Repo.HearingFor(Live.Route.Key) != null, !headphones).Where(x => x.On).ToList();
        _pipeline.Children.Clear();
        foreach (var stage in stages)
        {
            _pipeline.Children.Add(Form.RowButton(Ui.Text(stage.Name), () =>
            {
                if (CardOf(stage.Name) is { } c)
                {
                    EffectsPage.Open(c.Group, c.Card);
                }
                App.Main?.ShowSection("Effects");
            }, "Open " + stage.Name));
        }
        if (stages.Count == 0)
        {
            _pipeline.Children.Add(Note("Nothing is on."));
        }
    }

    private void OnLog() => DispatcherQueue.TryEnqueue(BuildLog);

    private void BuildLog()
    {
        _log.Children.Clear();
        foreach (var e in ReassertLog.Entries.TakeLast(12).Reverse())
        {
            _log.Children.Add(Note(e.Line()));
        }
        if (_log.Children.Count == 0)
        {
            _log.Children.Add(Note("Nothing yet."));
        }
    }

    private async Task Export()
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = "tone-events" };
            picker.FileTypeChoices.Add("Text", [".txt"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Main));
            if (await picker.PickSaveFileAsync() is { } file)
            {
                await File.WriteAllTextAsync(file.Path, ReassertLog.Export());
            }
        }
        catch (Exception ex)
        {
            Log.Error("Export the event log", ex);
        }
    }

    private async Task SelfCheck()
    {
        if (SessionHost.Session is not { } session)
        {
            _check.Children.Clear();
            _check.Children.Add(Note("The audio engine is not running."));
            return;
        }
        _run.IsEnabled = false;
        var status = Note("Starting…");
        _check.Children.Clear();
        _check.Children.Add(status);
        try
        {
            var results = await session.SelfCheck(s => DispatcherQueue.TryEnqueue(() => status.Text = s));
            _check.Children.Clear();
            foreach (var r in results)
            {
                var change = r.DeltaDb is { } db ? $"{Fmt.Db1((float)db)}{(r.DeltaHz is { } hz ? $", {hz:+0;-0;0} Hz" : "")}" : "No signal";
                _check.Children.Add(Ui.Row(r.Effect, Ui.Value(change)));
                if (r.Note.Length > 0)
                {
                    _check.Children.Add(Note(r.Note));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Self-check", ex);
            status.Text = "The self-check failed: " + ex.Message;
        }
        _run.IsEnabled = true;
    }
}
