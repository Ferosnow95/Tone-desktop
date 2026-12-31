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
using Microsoft.Windows.Storage.Pickers;

namespace Tone.Views;

/// <summary>Meters, the visualizer, what the sound passes through, the event log and the self-check.</summary>
public sealed partial class MonitorPage : Page, IEngineAware
{
    private static readonly string[] MeterNames = ["Input", "Before limiter", "Output"];
    private readonly ProgressBar[] _meters = new ProgressBar[6];
    private readonly TextBlock[] _levels = new TextBlock[3];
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
        // one row per point: left above right, both values on one line
        var meters = new StackPanel { Spacing = 6 };
        for (var i = 0; i < 3; i++)
        {
            var bars = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            for (var ch = 0; ch < 2; ch++)
            {
                var bar = new ProgressBar { Minimum = -48, Maximum = 0, Value = -48, MinHeight = 4, Height = 4 };
                bar.Foreground = ToneBrushes.Get("ToneTextBrush");
                bar.Background = ToneBrushes.Get("ToneLine3Brush");
                AutomationProperties.SetName(bar, $"{MeterNames[i]} {(ch == 0 ? "left" : "right")}");
                bars.Children.Add(bar);
                _meters[i * 2 + ch] = bar;
            }
            _levels[i] = Ui.Value("—");
            _levels[i].TextAlignment = TextAlignment.Right;
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            row.Children.Add(Ui.Text(MeterNames[i]));
            Grid.SetColumn(bars, 1);
            row.Children.Add(bars);
            Grid.SetColumn(_levels[i], 2);
            row.Children.Add(_levels[i]);
            meters.Children.Add(row);
        }
        var numbers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
        foreach (var (label, value) in new[] { ("Limiter reduction", _limiter), ("Over full scale", _clip), ("Missed blocks", _missed) })
        {
            numbers.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Ui.Label(label), value } });
        }
        meters.Children.Add(numbers);
        var reset = Ui.Secondary("Reset", (_, _) => Live.ResetMeters());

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
                Ui.TitledCard("Pipeline", _pipeline),
                Ui.TitledCard("Visualizer", _viz, _vizOn),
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
        for (var i = 0; i < 3; i++)
        {
            var levels = s == null ? null : i == 0 ? s.Meters.Input : i == 1 ? s.Meters.BeforeLimiter : s.Meters.Output;
            var text = new string[2];
            for (var ch = 0; ch < 2; ch++)
            {
                var db = levels?[ch] ?? -120f;
                _meters[i * 2 + ch].Value = Math.Clamp(db, -48, 0);
                text[ch] = db <= -119 ? "—" : Fmt.Db1(db).Replace(" dB", "");
            }
            _levels[i].Text = levels == null ? "—" : $"{text[0]} / {text[1]} dB";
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
        // the ten-point curve is the graph at the top of the page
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
            var title = PipelineStages.Title(stage.Name);
            _pipeline.Children.Add(Form.RowButton(Ui.Text(title), () =>
            {
                if (CardOf(stage.Name) is { } c)
                {
                    EffectsPage.Open(c.Group, c.Card);
                }
                App.Main?.ShowSection("Effects");
            }, "Open " + title));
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
            var picker = new FileSavePicker(App.Main!.AppWindow.Id) { SuggestedFileName = "tone-events" };
            picker.FileTypeChoices.Add("Text", [".txt"]);
            if (await picker.PickSaveFileAsync() is { } file)
            {
                await File.WriteAllTextAsync(file.Path, ReassertLog.Export());
            }
        }
        catch (Exception ex)
        {
            Log.Error("Export the event log", ex);
            await Pickers.Show(Pickers.Dialog("Export", new TextBlock { Text = "The log could not be saved: " + ex.Message, TextWrapping = TextWrapping.Wrap }, "OK"));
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
