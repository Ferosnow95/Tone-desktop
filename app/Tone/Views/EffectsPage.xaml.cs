using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Tone.Controls;
using Tone.Core;
using Grid = Microsoft.UI.Xaml.Controls.Grid;
using Tone.Engine;
using Tone.Services;
using Windows.System;

namespace Tone.Views;

/// <summary>
/// The start page: the live graph, one card per effect in three groups, and the selected card's controls in the
/// details column. Everything edits the output selected in the Outputs column.
/// </summary>
public sealed partial class EffectsPage : Page, IEngineAware
{
    private const int NoticeMs = 8000;

    private static int s_group;
    private static readonly string[] s_selected = ["bass", "reverb", "preamp"];

    private readonly SegmentedControl _scope = new() { Segments = "Custom,Link to Global" };
    private readonly PresetPicker _presets;
    private readonly MenuFlyout _copyMenu = new();
    private readonly CurveGraph _graph = new() { Height = 250 };
    private readonly SegmentedControl _shape = new() { Segments = string.Join(",", Enum.GetValues<EqShape>().Select(s => s.Label())) };
    private readonly ToneSlider _depth = new() { Minimum = 0, Maximum = 100, StepFrequency = 1, MaxWidth = 120 };
    private readonly TextBlock _depthValue = Ui.Value("");
    private readonly Button _original = Ui.Secondary("Hold for original");
    private readonly SegmentedControl _tabs = new() { Segments = string.Join(",", Effects.Groups) };
    private readonly ToneToggle _master = new();
    private readonly TextBlock _masterLabel = Ui.Label("");
    private readonly TextBlock _over = Ui.Value("");
    private readonly Button _preamp = Ui.Secondary("Lower preamp");
    private readonly Grid _cards = new() { ColumnSpacing = 10, RowSpacing = 10 };
    private readonly List<CardView> _views = [];
    private readonly StackPanel _details = new() { Spacing = 14, Padding = new Thickness(6, 12, 8, 16) };
    private readonly ScrollViewer _detailScroll;
    private readonly ToneToggle _detailSwitch = new();
    private Grid? _detailRow;
    private readonly TextBlock _trouble = Ui.Label("");
    private readonly TextBlock _channels = Ui.Label("");
    private CaptureFx? _before;
    private long _loweredAt;
    private bool _narrowGroup;
    private int _columns = 3;

    private sealed record CardView(Effect Effect, Border Border, TextBlock Title, TextBlock Value, ToneToggle? Toggle);

    public EffectsPage()
    {
        InitializeComponent();
        _detailScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _details };
        AutomationProperties.SetAutomationId(_detailScroll, "details");
        AutomationProperties.SetName(_detailScroll, "Effect settings");
        AutomationProperties.SetAutomationId(_detailSwitch, "detail-on");
        _presets = new PresetPicker(at =>
        {
            BuildCopyMenu(_copyMenu);
            _copyMenu.ShowAt(at);
        });
        Build();
        Loaded += (_, _) =>
        {
            Live.Changed += OnChanged;
            Live.StateChanged += UpdatePreamp;
            Rebuild();
        };
        Unloaded += (_, _) =>
        {
            Live.Changed -= OnChanged;
            Live.StateChanged -= UpdatePreamp;
            Compare(false);
        };
    }

    public void Refresh() => Rebuild();

    private const double OneRowTools = 650;

    private void Build()
    {
        AutomationProperties.SetName(_scope, "This output");
        _scope.SelectionChanged += (_, _) => Live.SetLinked(_scope.SelectedIndex == 1);
        Shell.HeaderControls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _scope, _presets.Button } };

        AutomationProperties.SetName(_shape, "Curve");
        AutomationProperties.SetAutomationId(_original, "original");
        _shape.SelectionChanged += (_, _) => SetShape((EqShape)_shape.SelectedIndex);
        AutomationProperties.SetName(_depth.Slider, "Depth");
        _depth.ValueChanged += (_, e) =>
        {
            var d = (int)e.NewValue;
            Live.Edit(p => p with { Tone = p.Tone.WithDepth(d) }, false);
        };

        _original.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            _original.CapturePointer(e.Pointer);
            Compare(true);
        }), true);
        _original.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => Compare(false)), true);
        _original.PointerCaptureLost += (_, _) => Compare(false);
        _original.LostFocus += (_, _) => Compare(false);
        foreach (var target in new UIElement[] { _original, _graph })
        {
            target.AddHandler(KeyDownEvent, new KeyEventHandler((_, e) => Space(e, true)), true);
            target.AddHandler(KeyUpEvent, new KeyEventHandler((_, e) => Space(e, false)), true);
        }
        _graph.HoldOriginal += Compare;
        _graph.BandPicked += () => Rebuild();
        _graph.TabStep += by => SelectGroup((s_group + by + Effects.Groups.Length) % Effects.Groups.Length);

        var look = Ui.IconButton("\uE9E9", "Graph and spectrum", 14);
        look.Flyout = new Flyout { Content = GraphOptions.Build(250) };
        AutomationProperties.SetAutomationId(_graph, "graph");

        // the slider takes what is left between the shapes and the buttons, so it gives way before they do
        var depthRow = new Grid { ColumnSpacing = 8 };
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
        {
            depthRow.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        }
        var depthLabel = Ui.Label("Depth");
        _depthValue.Width = 36;
        _depth.Width = double.NaN;
        Place(depthRow, depthLabel, 0);
        Place(depthRow, _depth, 1);
        Place(depthRow, _depthValue, 2);

        var toolbar = new Grid { ColumnSpacing = 12, RowSpacing = 8 };
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
        {
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        }
        toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // its frame ends at the last shape, also when it has a row to itself
        _shape.HorizontalAlignment = HorizontalAlignment.Left;
        Place(toolbar, _shape, 0);
        Place(toolbar, depthRow, 1);
        Place(toolbar, _original, 2);
        Place(toolbar, look, 3);

        var plot = new Grid { ColumnSpacing = 10 };
        plot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        plot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var meters = new LevelMeters { Margin = new Thickness(0, 0, 0, 0), Height = 228, VerticalAlignment = VerticalAlignment.Top };
        var meterBox = new StackPanel { Spacing = 4, Children = { meters, Ui.Label(" L    R") } };
        Place(plot, _graph, 0);
        Place(plot, meterBox, 1);
        var graphCard = new Region { Content = Ui.Card(new StackPanel { Spacing = 10, Children = { toolbar, plot } }, 14) };
        AutomationProperties.SetAutomationId(graphCard, "graph-card");
        AutomationProperties.SetAutomationId(depthLabel, "depth-label");
        AutomationProperties.SetAutomationId(_depthValue, "depth-value");
        AutomationProperties.SetAutomationId(look, "graph-options");

        AutomationProperties.SetName(_tabs, "Effect group");
        _tabs.SelectionChanged += (_, _) => SelectGroup(_tabs.SelectedIndex);
        AutomationProperties.SetAutomationId(_master, "group-on");
        _master.Toggled += (_, _) =>
        {
            var on = _master.IsOn;
            Live.Edit(p => p.With(s_group == 1 ? Toggle.Space : Toggle.Tone, on));
        };
        _preamp.Click += (_, _) => LowerOrUndo();
        AutomationProperties.SetAutomationId(_preamp, "preamp");
        var groupRow = new Grid { ColumnSpacing = 12 };
        foreach (var w in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
        {
            groupRow.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        }
        groupRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        groupRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        groupRow.RowSpacing = 8;
        AutomationProperties.SetLiveSetting(_over, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        Place(groupRow, _tabs, 0);
        Place(groupRow, _over, 1);
        Place(groupRow, _preamp, 2);
        Place(groupRow, _masterLabel, 4);
        Place(groupRow, _master, 5);

        var main = new StackPanel { Spacing = 14, Padding = new Thickness(0, 0, 12, 0), Children = { graphCard, groupRow, _cards } };
        _cards.SizeChanged += (_, e) =>
        {
            var columns = e.NewSize.Width < 600 ? 2 : 3;
            if (columns != _columns)
            {
                _columns = columns;
                Arrange();
            }
        };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = main };
        // laid out from the room there is, not from what the rows would like to have
        scroll.SizeChanged += (_, e) =>
        {
            var width = e.NewSize.Width - main.Padding.Right;
            // one row while there is room for the shapes, a labelled slider and the buttons; else the shapes alone,
            // and everything else on a full row under them
            var two = width - 30 < OneRowTools;
            Grid.SetColumnSpan(_shape, two ? 4 : 1);
            Grid.SetRow(depthRow, two ? 1 : 0);
            Grid.SetColumn(depthRow, two ? 0 : 1);
            Grid.SetColumnSpan(depthRow, two ? 2 : 1);
            Grid.SetRow(_original, two ? 1 : 0);
            Grid.SetRow(look, two ? 1 : 0);

            // the button and the group switch stay whole: the text goes first, then the button moves down
            var wrap = width < 560;
            _narrowGroup = width < 680;
            Grid.SetRow(_preamp, wrap ? 1 : 0);
            Grid.SetColumn(_preamp, wrap ? 0 : 2);
            UpdatePreamp();
        };
        Shell.MainContent = scroll;
        Shell.DetailsContent = _detailScroll;

        _trouble.TextWrapping = _channels.TextWrapping = TextWrapping.Wrap;
        _trouble.Foreground = ToneBrushes.Get("ToneWarningBrush");
        _detailSwitch.Toggled += (_, _) => Current().Set?.Invoke(_detailSwitch.IsOn);
    }

    private static void Place(Grid grid, FrameworkElement element, int column)
    {
        element.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private void Space(KeyRoutedEventArgs e, bool down)
    {
        if (e.Key == VirtualKey.Space)
        {
            Compare(down);
            e.Handled = true;
        }
    }

    private void Compare(bool on)
    {
        if (_graph.Comparing == on)
        {
            return;
        }
        _graph.Comparing = on;
        SessionHost.Session?.Compare(on);
        AutomationProperties.SetItemStatus(_original, on ? "Playing the original" : "");
        _original.Background = ToneBrushes.Get(on ? "ToneRaisedBrush" : "ToneTransparentBrush");
    }

    private void SetShape(EqShape shape) => Live.Edit(p =>
    {
        var t = p.Tone;
        return p with
        {
            Tone = shape switch
            {
                EqShape.Custom => t with { Shape = shape },
                EqShape.Flat => t with { Shape = shape, Gains = EqMath.ShapeGains(shape, 100) },
                _ => t with { Shape = shape, Base = shape, Gains = EqMath.ShapeGains(shape, t.Depth) },
            },
        };
    });

    private void BuildCopyMenu(MenuFlyout menu)
    {
        menu.Items.Clear();
        var others = OutputState.Outputs.Where(o => o.Id != OutputState.SelectedId && !OutputState.IsDisabled(o)).ToList();
        if (others.Count == 0)
        {
            menu.Items.Add(new MenuFlyoutItem { Text = "No other output", IsEnabled = false });
            return;
        }
        foreach (var o in others)
        {
            var item = new MenuFlyoutItem { Text = OutputState.ShortName(o) };
            item.Click += (_, _) => Live.CopyTo([o]);
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        var all = new MenuFlyoutItem { Text = "All other outputs" };
        all.Click += (_, _) => Live.CopyTo(others);
        menu.Items.Add(all);
    }

    internal void ShowCopyMenu()
    {
        BuildCopyMenu(_copyMenu);
        _copyMenu.ShowAt(_presets.Button);
    }

    internal void ShowPresets() => _presets.Show();

    /// <summary>Opens a card from elsewhere (the pipeline in Settings).</summary>
    public static void Open(int group, string card)
    {
        s_group = group;
        s_selected[group] = card;
    }

    private void SelectGroup(int group)
    {
        s_group = group;
        Rebuild();
    }

    private Effect Current() => Effects.Of(s_group).FirstOrDefault(e => e.Id == s_selected[s_group]) ?? Effects.Of(s_group)[0];

    private void Select(Effect effect)
    {
        s_selected[s_group] = effect.Id;
        _graph.ParametricSelected = effect.Id == "parametric";
        BuildDetails();
        Update();
    }

    private void Rebuild()
    {
        if (SessionHost.Store == null)
        {
            return;
        }
        _tabs.SelectedIndex = s_group;
        BuildCards();
        _graph.ParametricSelected = Current().Id == "parametric";
        BuildDetails();
        Update();
    }

    private void OnChanged(bool rebuild)
    {
        if (rebuild)
        {
            // not from inside the handler of a control that the rebuild replaces
            DispatcherQueue.TryEnqueue(() =>
            {
                BuildDetails();
                Update();
            });
        }
        else
        {
            Update();
        }
    }

    private void BuildCards()
    {
        _views.Clear();
        foreach (var effect in Effects.Of(s_group))
        {
            var title = Ui.Text(effect.Title);
            title.Foreground = ToneBrushes.Get("ToneTextBrush");
            title.FontSize = 14;
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            AutomationProperties.SetAutomationId(title, "title:" + effect.Id);
            var value = Ui.Label("");
            value.HorizontalAlignment = HorizontalAlignment.Right;
            value.VerticalAlignment = VerticalAlignment.Center;
            value.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
            Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
            var texts = new Grid { ColumnSpacing = 8 };
            texts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            texts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var room = new Grid { Children = { value } };
            // with hardly any room the value goes, so that the title is not cut for it
            room.SizeChanged += (_, e) => value.Opacity = e.NewSize.Width < 36 ? 0 : 1;
            Place(texts, title, 0);
            Place(texts, room, 1);
            var open = Form.CardButton(texts, () => Select(effect), effect.Title);
            AutomationProperties.SetAutomationId(open, "card:" + effect.Id);
            open.Padding = new Thickness(14, 0, effect.Set == null ? 14 : 54, 0);
            ToneToggle? toggle = null;
            var content = new Grid();
            var border = Ui.Card(content, 0);
            content.Children.Add(Form.Wash(border));
            content.Children.Add(open);
            if (effect.Set is { } set)
            {
                toggle = new ToneToggle { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 12, 0) };
                AutomationProperties.SetName(toggle, effect.Title);
                AutomationProperties.SetAutomationId(toggle, "on:" + effect.Id);
                toggle.Toggled += (_, _) =>
                {
                    s_selected[s_group] = effect.Id;
                    set(toggle.IsOn);
                };
                content.Children.Add(toggle);
            }
            border.Height = 60;
            border.Tapped += (_, _) => Select(effect);
            _views.Add(new CardView(effect, border, title, value, toggle));
        }
        Arrange();
    }

    private void Arrange()
    {
        _cards.Children.Clear();
        _cards.ColumnDefinitions.Clear();
        _cards.RowDefinitions.Clear();
        for (var i = 0; i < _columns; i++)
        {
            _cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        for (var i = 0; i < _views.Count; i++)
        {
            if (i % _columns == 0)
            {
                _cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            Grid.SetColumn(_views[i].Border, i % _columns);
            Grid.SetRow(_views[i].Border, i / _columns);
            _cards.Children.Add(_views[i].Border);
        }
    }

    private void BuildDetails()
    {
        var focused = XamlRoot != null && FocusManager.GetFocusedElement(XamlRoot) is FrameworkElement f && IsInDetails(f)
            ? AutomationProperties.GetName(f) : null;
        var effect = Current();
        _details.Children.Clear();
        var title = Ui.Title(effect.Title);
        title.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetName(_detailSwitch, effect.Title);
        _detailSwitch.Visibility = effect.Set == null ? Visibility.Collapsed : Visibility.Visible;
        // the switch is reused: it has to leave the last build's row first (Parent is null once that row is out of the tree)
        _detailRow?.Children.Clear();
        _details.Children.Add(_detailRow = Form.Split(title, _detailSwitch));
        if (effect.About != null)
        {
            var about = Ui.Text(effect.About);
            about.TextWrapping = TextWrapping.Wrap;
            _details.Children.Add(about);
        }
        _details.Children.Add(_trouble);
        _details.Children.Add(Ui.Divider());
        var form = new Form();
        try
        {
            effect.Details(form);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("Details of " + effect.Id, ex);
            form.Warn(ex.Message);
        }
        _details.Children.Add(form.Panel);
        _details.Children.Add(_channels);
        if (focused is { Length: > 0 })
        {
            _details.UpdateLayout();
            Named(form.Panel, focused)?.Focus(FocusState.Programmatic);
        }
    }

    private bool IsInDetails(DependencyObject o)
    {
        for (DependencyObject? p = o; p != null; p = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(p))
        {
            if (p == _details)
            {
                return true;
            }
        }
        return false;
    }

    private static Control? Named(DependencyObject root, string name)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Control c && AutomationProperties.GetName(c) == name)
            {
                return c;
            }
            if (Named(child, name) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private void Update()
    {
        var p = Live.Profile;
        Shell.Title = OutputState.Selected is { } d ? OutputState.ShortName(d) : "Global";
        _presets.Update();
        _scope.SelectedIndex = Live.Linked ? 1 : 0;
        _shape.SelectedIndex = (int)p.Tone.Shape;
        var depth = p.Tone.ShownDepth;
        if ((int)_depth.Value != depth)
        {
            _depth.Value = depth;
        }
        _depthValue.Text = depth + "%";
        // nothing to scale on a flat curve: the slider says so instead of doing nothing
        _depth.IsEnabled = p.Tone.HasDepth && p.Switches.EqOn;
        // Tone and Dynamics share one switch, as on the phone
        var master = s_group == 1 ? 1 : 0;
        _masterLabel.Text = Presets.Masters[master];
        AutomationProperties.SetName(_master, Presets.Masters[master]);
        _master.IsOn = Presets.MasterOn(p, master);
        var current = Current();
        foreach (var v in _views)
        {
            var on = v.Effect.IsOn?.Invoke() ?? true;
            if (v.Toggle != null)
            {
                v.Toggle.IsOn = on;
            }
            // trouble takes the value's place; all of it is in the details and the tooltip
            var trouble = on ? v.Effect.Trouble?.Invoke() : null;
            v.Value.Text = trouble ?? (on ? v.Effect.Value?.Invoke() : null) ?? "";
            v.Value.Foreground = ToneBrushes.Get(trouble != null ? "ToneWarningBrush" : "ToneLabelBrush");
            ToolTipService.SetToolTip(v.Border, trouble);
            var selected = v.Effect.Id == current.Id;
            v.Border.Background = ToneBrushes.Get(selected ? "ToneSelectedBrush" : "ToneCardBrush");
            v.Border.BorderBrush = ToneBrushes.Get(selected ? "ToneSelectedBorderBrush" : "ToneCardBorderBrush");
            // switched off by the group switch: still editable and readable, the switches fade
            if (v.Toggle != null)
            {
                v.Toggle.Opacity = _master.IsOn ? 1 : 0.5;
            }
            v.Title.Foreground = ToneBrushes.Get(_master.IsOn ? "ToneTextBrush" : "ToneLabelBrush");
        }
        _detailSwitch.IsOn = current.IsOn?.Invoke() ?? true;
        var why = (current.IsOn?.Invoke() ?? true) ? current.Trouble?.Invoke() : null;
        _trouble.Text = why ?? "";
        _trouble.Visibility = why == null ? Visibility.Collapsed : Visibility.Visible;
        var many = App.Demo ? App.DemoPage == "surround" : WindowsOutput.Channels(Live.Route.Address) > 2;
        _channels.Text = many ? "Only front left and right are processed." : "";
        _channels.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
        UpdatePreamp();
    }

    /// <summary>"Lower preamp" shows when something went over full scale; then what it did, with Undo.</summary>
    private void UpdatePreamp()
    {
        var excess = Live.SelectedPlays ? Live.State?.Meters.ExcessDb ?? 0 : 0;
        if (_before != null && (Environment.TickCount64 - _loweredAt > NoticeMs || Live.Profile.Capture.Trim >= 0))
        {
            _before = null;
        }
        var over = excess > 0;
        _over.Text = over ? $"{excess:0.0} dB over" : _before != null ? $"Preamp lowered to {Fmt.Db1(Live.Profile.Capture.Trim)}" : "";
        _preamp.Content = over ? "Lower preamp" : "Undo";
        _preamp.Visibility = over || _before != null ? Visibility.Visible : Visibility.Collapsed;
        _over.Visibility = _preamp.Visibility == Visibility.Visible && !_narrowGroup ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LowerOrUndo()
    {
        var excess = Live.State?.Meters.ExcessDb ?? 0;
        if (excess > 0)
        {
            _before ??= Live.Profile.Capture;
            _loweredAt = Environment.TickCount64;
            Live.Edit(p => p with { Capture = p.Capture.Lowered(excess) });
        }
        else if (_before is { } old && Environment.TickCount64 - _loweredAt > 600)
        {
            // the button takes the place of the one just pressed, so a double click must not undo at once
            _before = null;
            Live.Edit(p => p with { Capture = p.Capture with { TrimDb = old.TrimDb, TrimOn = old.TrimOn } });
        }
        Live.ResetMeters();
        UpdatePreamp();
    }
}
