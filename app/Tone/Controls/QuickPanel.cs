using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Tone.Audio;
using Tone.Services;

namespace Tone.Controls;

/// <summary>
/// The quick controls shared by the tray flyout and the mini window: processing switch, connected outputs
/// in priority order (playing one marked in accent, with its volume), the master switches, style and preset.
/// </summary>
public sealed partial class QuickPanel : UserControl
{

    private readonly bool _compact;
    private readonly ToneToggle _power = new();
    private readonly StackPanel _outputs = new() { Spacing = 4 };
    private readonly ComboBox _preset = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "None" };
    private readonly ComboBox _style = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "None" };
    private readonly ToneToggle[] _fx = new ToneToggle[Presets.Masters.Length];
    private bool _updating;

    public event Action? OpenRequested;
    public event Action? MiniRequested;

    public QuickPanel(bool compact)
    {
        _compact = compact;
        var title = Ui.Title("Tone");
        var head = Ui.Row("", _power);
        head.Children.Insert(0, title);
        head.Children.RemoveAt(1);

        _power.Toggled += (_, _) =>
        {
            if (!_updating)
            {
                App.Main?.SetPower(_power.IsOn);
            }
        };
        _preset.SelectionChanged += (_, _) =>
        {
            if (_updating || _preset.SelectedItem is not string name || Presets.List().FirstOrDefault(p => p.Name == name) is not { } preset)
            {
                return;
            }
            try
            {
                Presets.Apply(preset);
            }
            catch (Exception ex)
            {
                Diagnostics.Log.Failure("Apply preset", ex);
            }
        };

        _style.SelectionChanged += (_, _) =>
        {
            if (!_updating && Core.EffectStyle.All.FirstOrDefault(x => x.Label == _style.SelectedItem as string) is { } style)
            {
                Presets.ApplyStyle(style);
            }
        };

        var fxGrid = new Grid { ColumnSpacing = 6 };
        for (int i = 0; i < _fx.Length; i++)
        {
            int index = i;
            fxGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _fx[i] = new ToneToggle { HorizontalAlignment = HorizontalAlignment.Center };
            _fx[i].Toggled += (_, _) =>
            {
                if (_updating)
                {
                    return;
                }
                bool on = _fx[index].IsOn;
                Live.Edit(p => Presets.MasterSet(p, index, on));
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_fx[i], Presets.Masters[i]);
            var label = Ui.Label(Presets.Masters[i]);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var col = new StackPanel { Spacing = 6, Children = { _fx[i], label } };
            Grid.SetColumn(col, i);
            fxGrid.Children.Add(col);
        }

        var stack = new StackPanel { Spacing = compact ? 12 : 16, Children = { head, Ui.Divider(), _outputs, fxGrid } };
        if (!compact)
        {
            stack.Children.Add(Ui.Section("Style", _style));
            stack.Children.Add(Ui.Section("Preset", _preset));
        }
        var buttons = new Grid { ColumnSpacing = 8 };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var open = Ui.Primary("Open Tone", (_, _) => OpenRequested?.Invoke());
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        buttons.Children.Add(open);
        if (!compact)
        {
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var mini = Ui.Secondary("Mini", (_, _) => MiniRequested?.Invoke());
            mini.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(mini, 1);
            buttons.Children.Add(mini);
        }
        stack.Children.Add(buttons);

        Content = new Border
        {
            Background = ToneBrushes.Get("ToneShellBrush"),
            BorderBrush = ToneBrushes.Get("ToneBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(compact ? 14 : 18),
            Child = stack,
        };

        Loaded += (_, _) =>
        {
            OutputState.DevicesChanged += Refresh;
            Live.Changed += OnProfile;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            OutputState.DevicesChanged -= Refresh;
            Live.Changed -= OnProfile;
        };
    }

    private void OnProfile(bool rebuild)
    {
        if (rebuild)
        {
            Refresh();
        }
    }

    public void Refresh()
    {
        _updating = true;
        try
        {
            _power.IsOn = Settings.Current.Power;
            _style.ItemsSource = Core.EffectStyle.All.Select(x => x.Label).ToList();
            _style.SelectedItem = Live.Profile.StyleLabel;
            _preset.ItemsSource = Presets.List().Select(p => p.Name).ToList();
            _preset.SelectedItem = Presets.InUse(Live.Route.Key);
            for (int i = 0; i < _fx.Length; i++)
            {
                _fx[i].IsOn = Presets.MasterOn(Live.Profile, i);
            }
            _outputs.Children.Clear();
            foreach (var d in OutputState.Outputs)
            {
                _outputs.Children.Add(OutputRow(d));
            }
            if (_outputs.Children.Count == 0)
            {
                _outputs.Children.Add(Ui.Label("No outputs connected"));
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private UIElement OutputRow(Engine.DeviceInfo d)
    {
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = ToneBrushes.Get(d.IsOutput ? "ToneAccentBrush" : "ToneTransparentBrush") };
        var name = new TextBlock { Text = OutputState.ShortName(d), FontSize = 13, FontWeight = d.IsOutput ? FontWeights.SemiBold : FontWeights.Normal, Foreground = ToneBrushes.Get(d.IsOutput ? "ToneTextBrush" : OutputState.IsOn(d) ? "ToneTextSecondaryBrush" : "ToneLabelBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 6, 0, 6), Background = ToneBrushes.Get("ToneTransparentBrush") };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(bar);
        var icon = Ui.Icon(OutputState.Glyph(d));
        icon.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(icon, 1);
        row.Children.Add(icon);
        var right = new StackPanel { Spacing = 4 };
        right.Children.Add(name);
        if (d.IsOutput)
        {
            var inUse = Ui.Label("In use");
            inUse.Foreground = ToneBrushes.Get("ToneAccentBrush");
            right.Children.Add(inUse);
            var slider = new ToneSlider { Minimum = 0, Maximum = 100, StepFrequency = 1, Value = CoreAudio.GetVolume(d.Id) ?? 0 };
            slider.ValueChanged += (_, e) => CoreAudio.SetVolume(d.Id, (int)e.NewValue);
            right.Children.Add(slider);
        }
        Grid.SetColumn(right, 2);
        row.Children.Add(right);
        if (!OutputState.IsOn(d))
        {
            // tapping it turns it on and uses it
            icon.Opacity = 0.4;
            ToolTipService.SetToolTip(row, "Off. Turn on and use");
        }
        if (!d.IsOutput)
        {
            row.Tapped += (_, _) => OutputState.Use(d.Id);
            row.PointerEntered += (_, _) => row.Background = ToneBrushes.Get("ToneRaisedBrush");
            row.PointerExited += (_, _) => row.Background = ToneBrushes.Get("ToneTransparentBrush");
        }
        return row;
    }
}
