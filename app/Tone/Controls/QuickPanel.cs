using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Tone.Audio;
using Tone.Services;

namespace Tone.Controls;

/// <summary>
/// The quick controls shared by the tray flyout and the mini window: processing switch, connected outputs
/// in priority order (playing one marked in accent, with its volume), mode, quick effect toggles.
/// </summary>
public sealed partial class QuickPanel : UserControl
{
    public static readonly string[] Modes = ["Music", "Movies", "Games", "Voice"];
    private static readonly string[] EffectNames = ["Fidelity", "Ambience", "Surround", "Boost", "Bass"];

    private readonly bool _compact;
    private readonly ToneToggle _power = new();
    private readonly StackPanel _outputs = new() { Spacing = 4 };
    private readonly SegmentedControl _mode = new() { Segments = string.Join(",", Modes) };
    private readonly ToneToggle[] _fx = new ToneToggle[5];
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
        _mode.SelectionChanged += (_, _) =>
        {
            if (_updating || _mode.SelectedIndex < 0)
            {
                return;
            }
            Settings.Current.Mode = Modes[_mode.SelectedIndex];
            ApplyMode(Settings.Current.Mode);
        };

        var fxGrid = new Grid { ColumnSpacing = 6 };
        for (int i = 0; i < 5; i++)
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
                var p = OutputState.EffectiveProfile(OutputState.ActiveId);
                p.EffectOn[index] = _fx[index].IsOn;
                if (p.EffectOn[index] && p.Effects[index] <= 0)
                {
                    p.Effects[index] = 5;
                }
                OutputState.ProfileEdited(OutputState.ActiveId);
            };
            var label = Ui.Label(EffectNames[i]);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var col = new StackPanel { Spacing = 6, Children = { _fx[i], label } };
            Grid.SetColumn(col, i);
            fxGrid.Children.Add(col);
        }

        var stack = new StackPanel { Spacing = compact ? 12 : 16, Children = { head, Ui.Divider(), _outputs } };
        if (!compact)
        {
            stack.Children.Add(Ui.Section("Mode", _mode));
        }
        stack.Children.Add(Ui.Section("Effects", fxGrid));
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
            OutputState.ProfileChanged += Refresh;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            OutputState.DevicesChanged -= Refresh;
            OutputState.ProfileChanged -= Refresh;
        };
    }

    /// <summary>Applies the factory preset that matches a mode to the playing output.</summary>
    public static void ApplyMode(string mode)
    {
        string[] keys = mode switch
        {
            "Games" => ["Gaming", "Game"],
            "Voice" => ["Voice", "Podcast", "Speech"],
            "Movies" => ["Movie", "Cinema"],
            _ => ["Music"],
        };
        var preset = Presets.List().FirstOrDefault(p => keys.Any(k => p.Name.Contains(k, StringComparison.OrdinalIgnoreCase)));
        if (preset != null)
        {
            try
            {
                Presets.ApplyTo(preset, OutputState.ActiveId);
            }
            catch (Exception ex)
            {
                Diagnostics.Log.Error("Apply mode", ex);
            }
        }
        Settings.Save();
    }

    public void Refresh()
    {
        _updating = true;
        try
        {
            _power.IsOn = Settings.Current.Power;
            _mode.SelectedIndex = Math.Max(0, Array.IndexOf(Modes, Settings.Current.Mode));
            var p = OutputState.EffectiveProfile(OutputState.ActiveId);
            for (int i = 0; i < 5; i++)
            {
                _fx[i].IsOn = p.EffectOn[i];
            }
            _outputs.Children.Clear();
            foreach (var d in OutputState.Outputs.Where(o => !o.IsExcluded))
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
        var name = new TextBlock { Text = OutputState.ShortName(d), FontSize = 13, FontWeight = d.IsOutput ? FontWeights.SemiBold : FontWeights.Normal, Foreground = ToneBrushes.Get(d.IsOutput ? "ToneTextBrush" : "ToneTextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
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
            var slider = new ToneSlider { Minimum = 0, Maximum = 100, StepFrequency = 1, Value = CoreAudio.GetVolume(d.Id) ?? 0 };
            slider.ValueChanged += (_, e) => CoreAudio.SetVolume(d.Id, (int)e.NewValue);
            right.Children.Add(slider);
        }
        Grid.SetColumn(right, 2);
        row.Children.Add(right);
        if (!d.IsOutput)
        {
            row.Tapped += (_, _) => OutputState.Play(d.Id);
            row.PointerEntered += (_, _) => row.Background = ToneBrushes.Get("ToneRaisedBrush");
            row.PointerExited += (_, _) => row.Background = ToneBrushes.Get("ToneTransparentBrush");
        }
        return row;
    }
}
