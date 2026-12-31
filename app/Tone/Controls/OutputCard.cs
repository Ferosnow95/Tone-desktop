using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tone.Audio;
using Tone.Engine;
using Tone.Services;

namespace Tone.Controls;

/// <summary>An item in the Outputs column. DataContext is an <see cref="OutputItem"/>.</summary>
public sealed class OutputItem(string id)
{
    public string Id { get; } = id;
}

/// <summary>
/// Output card: device node (volume ring, accent when playing), name, connection, exclude toggle,
/// and a footer with the volume. On hover the node shows a drag handle and the footer the priority number.
/// </summary>
public sealed partial class OutputCard : UserControl
{
    private const string HandleGlyph = "";

    private readonly Border _card;
    private readonly DeviceNode _node;
    private readonly TextBlock _name;
    private readonly TextBlock _meta;
    private readonly ToneToggle _toggle;
    private readonly TextBlock _stats;
    private readonly ToneSlider _volume = new() { Minimum = 0, Maximum = 100, StepFrequency = 1, Visibility = Visibility.Collapsed };
    private readonly TextBlock _volumeValue;
    private readonly Border _chip;
    private readonly TextBlock _chipText;
    private readonly Microsoft.UI.Xaml.Shapes.Ellipse _liveDot;
    private string _glyph = "";
    private bool _hover;
    private bool _updating;

    public OutputCard()
    {
        _node = new DeviceNode { ShowRing = true, IsHitTestVisible = false };
        var nodeBox = new Viewbox { Width = 40, Height = 40, Child = _node };

        _name = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = ToneBrushes.Get("ToneTextBrush") };
        _meta = new TextBlock { FontSize = 12, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = ToneBrushes.Get("ToneLabelBrush") };
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _name, _meta } };

        _toggle = new ToneToggle { VerticalAlignment = VerticalAlignment.Center };
        _toggle.Toggled += OnToggled;
        ToolTipService.SetToolTip(_toggle, "On: enabled in Windows. Off: disabled in Windows (it leaves the Windows sound list).");

        var top = new Grid { ColumnSpacing = 10 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(nodeBox);
        Grid.SetColumn(names, 1);
        top.Children.Add(names);
        Grid.SetColumn(_toggle, 2);
        top.Children.Add(_toggle);

        _chipText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = ToneBrushes.Get("ToneTextBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _chip = new Border { MinWidth = 18, Height = 18, Padding = new Thickness(4, 0, 4, 0), CornerRadius = new CornerRadius(4), Background = ToneBrushes.Get("ToneRaisedBrush"), Child = _chipText, Opacity = 0 };
        ToolTipService.SetToolTip(_chip, "Priority");
        _stats = new TextBlock { FontSize = 12, FontWeight = FontWeights.Medium, Foreground = ToneBrushes.Get("ToneTextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center };
        _liveDot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 6, Height = 6, Fill = ToneBrushes.Get("ToneAccentBrush"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        ToolTipService.SetToolTip(_liveDot, "Playing now");
        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(_chip);
        Grid.SetColumn(_stats, 1);
        footer.Children.Add(_stats);
        // Only the selected card shows its volume, as a small slider.
        _volumeValue = new TextBlock { FontSize = 12, FontWeight = FontWeights.Medium, Foreground = ToneBrushes.Get("ToneValueBrush"), VerticalAlignment = VerticalAlignment.Center, Width = 24, TextAlignment = TextAlignment.Right, Visibility = Visibility.Collapsed };
        var volumeRow = new Grid { ColumnSpacing = 8 };
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        volumeRow.Children.Add(_volume);
        Grid.SetColumn(_volumeValue, 1);
        volumeRow.Children.Add(_volumeValue);
        Grid.SetColumn(volumeRow, 1);
        footer.Children.Add(volumeRow);
        _volume.ValueChanged += (_, e) =>
        {
            if (_updating || Id is not { } vid)
            {
                return;
            }
            CoreAudio.SetVolume(vid, (int)e.NewValue);
            _volumeValue.Text = ((int)e.NewValue).ToString();
            _node.Volume = e.NewValue / 100.0;
        };
        Grid.SetColumn(_liveDot, 2);
        footer.Children.Add(_liveDot);

        var divider = new Border { Height = 1, Background = ToneBrushes.Get("ToneDividerBrush") };
        _card = new Border
        {
            Background = ToneBrushes.Get("ToneCardBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Child = new StackPanel { Spacing = 10, Children = { top, divider, footer } },
        };
        Content = _card;

        PointerEntered += (_, _) => { _hover = true; UpdateHover(); };
        PointerExited += (_, _) => { _hover = false; UpdateHover(); };
        DataContextChanged += (_, _) => Render();
        Loaded += (_, _) =>
        {
            OutputState.DevicesChanged += Render;
            OutputState.SelectionChanged += Render;
            Render();
        };
        Unloaded += (_, _) =>
        {
            OutputState.DevicesChanged -= Render;
            OutputState.SelectionChanged -= Render;
        };
    }

    private string? Id => (DataContext as OutputItem)?.Id;

    public void Render()
    {
        var d = OutputState.Outputs.FirstOrDefault(o => o.Id == Id);
        if (d == null)
        {
            return;
        }
        _updating = true;
        bool selected = d.Id == OutputState.SelectedId;
        _card.BorderBrush = ToneBrushes.Get(selected ? "ToneSelectedBorderBrush" : "ToneCardBorderBrush");
        _card.Background = ToneBrushes.Get(selected ? "ToneSelectedBrush" : "ToneCardBrush");
        bool disabled = OutputState.IsDisabled(d);
        bool dim = disabled || d.IsExcluded;
        _card.Opacity = dim ? 0.5 : 1;
        _name.Text = OutputState.ShortName(d);
        _meta.Text = OutputState.Meta(d);
        _toggle.IsOn = !disabled;
        int volume = App.Demo ? 70 : CoreAudio.GetVolume(d.Id) ?? 0;
        _node.Volume = dim ? 0 : volume / 100.0;
        _node.IsActive = d.IsOutput;
        _glyph = OutputState.Glyph(d);
        _stats.Text = disabled ? "Disabled in Windows" : d.IsExcluded ? "Not used by Tone" : "";
        bool showVolume = selected && !dim;
        _volume.Visibility = _volumeValue.Visibility = showVolume ? Visibility.Visible : Visibility.Collapsed;
        _stats.Visibility = showVolume ? Visibility.Collapsed : Visibility.Visible;
        if (showVolume)
        {
            _volume.Value = volume;
            _volumeValue.Text = volume.ToString();
        }
        _liveDot.Visibility = d.IsOutput ? Visibility.Visible : Visibility.Collapsed;
        int priority = OutputState.Outputs.Where(o => !o.IsExcluded && !OutputState.IsDisabled(o)).ToList().FindIndex(o => o.Id == d.Id);
        _chipText.Text = priority < 0 ? "—" : (priority + 1).ToString();
        AutomationPropertiesHelper(d, priority);
        UpdateHover();
        _updating = false;
    }

    private void AutomationPropertiesHelper(DeviceInfo d, int priority) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this,
            $"{d.Name}, {(priority < 0 ? "disabled" : "priority " + (priority + 1))}{(d.IsOutput ? ", playing" : "")}");

    private void UpdateHover()
    {
        _node.Glyph = _hover ? HandleGlyph : _glyph;
        _chip.Opacity = _hover ? 1 : 0;
    }

    private void OnToggled(object? sender, EventArgs e)
    {
        if (_updating || Id is not { } id)
        {
            return;
        }
        OutputState.SetEnabled(id, _toggle.IsOn);
    }
}
