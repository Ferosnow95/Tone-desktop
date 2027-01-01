using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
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
/// A device card, output or input: device node (volume ring, accent when in use), name, connection and the on/off
/// switch. "In use" and blue say where the sound goes; the grey fill of a selected output only says whose effects are
/// shown. On hover or focus a card that could be used offers "Use" and shows its priority next to the name.
/// </summary>
public sealed partial class OutputCard : UserControl
{
    private const string HandleGlyph = "\uE76F";
    private const string MicGlyph = "\uE720";
    private const double SlotWidth = 40;
    private const double ChipRoom = 24;
    private const double CardSpacing = 8;

    private readonly string? _input;
    private readonly Border _card;
    private readonly DeviceNode _node;
    private readonly Viewbox _nodeBox;
    private readonly TextBlock _name;
    private readonly TextBlock _meta;
    private readonly StackPanel _names;
    private readonly ToneToggle _toggle;
    private readonly Button _use;
    private readonly Button _useHere;
    private readonly StackPanel _footer;
    private readonly Grid _volumeRow;
    private readonly ToneSlider _volume = new() { Minimum = 0, Maximum = 100, StepFrequency = 1 };
    private readonly TextBlock _volumeValue;
    private readonly Border _chip;
    private readonly TextBlock _chipText;
    private FrameworkElement? _host;
    private string _glyph = "";
    private bool _hover;
    private bool _focus;
    private bool _updating;

    /// <summary>A card for an input, which is not in a list and cannot be selected.</summary>
    public OutputCard(string inputId) : this()
    {
        _input = inputId;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
    }

    public OutputCard()
    {
        _node = new DeviceNode { ShowRing = true, IsHitTestVisible = false };
        _nodeBox = new Viewbox { Width = 36, Height = 36, Child = _node };

        _name = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = ToneBrushes.Get("ToneTextBrush") };
        _meta = new TextBlock { FontSize = 12, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = ToneBrushes.Get("ToneLabelBrush") };
        _chipText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = ToneBrushes.Get("ToneTextBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _chip = new Border { MinWidth = 18, Height = 18, Padding = new Thickness(3, 0, 3, 0), CornerRadius = new CornerRadius(4), Background = ToneBrushes.Get("ToneRaisedBrush"), Child = _chipText, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _name, _chip } };
        _names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, Children = { nameRow, _meta } };
        _names.SizeChanged += (_, _) => FitName();

        _use = Ui.Secondary("Use", (_, _) => UseThis());
        _use.Height = 28;
        _use.MinWidth = 0;
        _use.Width = SlotWidth;
        _use.Padding = new Thickness(0);
        _use.FontSize = 12;
        _use.VerticalAlignment = VerticalAlignment.Center;
        // lies over the end of the texts, which make way for it only while it shows
        _use.HorizontalAlignment = HorizontalAlignment.Right;
        _use.GotFocus += (_, _) => { _focus = true; UpdateHover(); };

        _toggle = new ToneToggle { VerticalAlignment = VerticalAlignment.Center };
        _toggle.Toggled += OnToggled;
        ToolTipService.SetToolTip(_toggle, "On: enabled in Windows and used by Tone. Off: disabled in Windows; it stays listed here.");

        var top = new Grid { ColumnSpacing = CardSpacing };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(_nodeBox);
        Grid.SetColumn(_names, 1);
        top.Children.Add(_names);
        Grid.SetColumn(_use, 1);
        top.Children.Add(_use);
        Grid.SetColumn(_toggle, 2);
        top.Children.Add(_toggle);

        // Only the selected card shows its volume, as a small slider.
        _volumeValue = new TextBlock { FontSize = 12, FontWeight = FontWeights.Medium, Foreground = ToneBrushes.Get("ToneValueBrush"), VerticalAlignment = VerticalAlignment.Center, Width = 24, TextAlignment = TextAlignment.Right };
        _volumeRow = new Grid { ColumnSpacing = 8 };
        _volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _volumeRow.Children.Add(_volume);
        Grid.SetColumn(_volumeValue, 1);
        _volumeRow.Children.Add(_volumeValue);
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
        _useHere = Ui.Secondary("Use this device", (_, _) => UseThis());
        _useHere.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAutomationId(_useHere, "use-this");
        var divider = new Border { Height = 1, Background = ToneBrushes.Get("ToneDividerBrush") };
        _footer = new StackPanel { Spacing = 8, Children = { divider, _useHere, _volumeRow }, Visibility = Visibility.Collapsed };
        _card = new Border
        {
            Background = ToneBrushes.Get("ToneCardBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 11, 12, 11),
            Child = new StackPanel { Spacing = 8, Children = { top, _footer } },
        };
        Content = _card;

        // two quick taps on the switch or a button are not "use this device"
        _toggle.DoubleTapped += (_, e) => e.Handled = true;
        _use.DoubleTapped += (_, e) => e.Handled = true;
        _footer.DoubleTapped += (_, e) => e.Handled = true;
        DoubleTapped += (_, _) => UseThis();

        PointerEntered += (_, _) => { _hover = true; UpdateHover(); };
        PointerExited += (_, _) => { _hover = false; UpdateHover(); };
        DataContextChanged += (_, _) => Render();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public string? Id => _input ?? (DataContext as OutputItem)?.Id;

    private bool IsInput => _input != null;

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // a card that is moved can be loaded again without having been unloaded
        Detach();
        // an output card's focus and menu are its list item's
        _host = this;
        for (DependencyObject? at = this; !IsInput && at != null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is ListViewItem item)
            {
                _host = item;
                break;
            }
        }
        _host.ContextFlyout = DeviceMenu.For(() => Id);
        _host.GotFocus += OnHostFocus;
        _host.LostFocus += OnHostFocus;
        if (!IsInput)
        {
            OutputState.DevicesChanged += Render;
            OutputState.SelectionChanged += Render;
        }
        Render();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // a late event of a card that is back already changes nothing
        if (!IsLoaded)
        {
            Detach();
        }
    }

    private void Detach()
    {
        if (_host != null)
        {
            _host.GotFocus -= OnHostFocus;
            _host.LostFocus -= OnHostFocus;
        }
        OutputState.DevicesChanged -= Render;
        OutputState.SelectionChanged -= Render;
    }

    private void OnHostFocus(object sender, RoutedEventArgs e)
    {
        _focus = false;
        for (var at = XamlRoot == null ? null : FocusManager.GetFocusedElement(XamlRoot) as DependencyObject; at != null; at = VisualTreeHelper.GetParent(at))
        {
            if (at == _host)
            {
                _focus = true;
                break;
            }
        }
        UpdateHover();
    }

    private void UseThis()
    {
        if (Id is { } id && OutputState.Find(id) is { IsOutput: false })
        {
            OutputState.Use(id);
        }
    }

    public void Render()
    {
        if (Id is not { } id || OutputState.Find(id) is not { } d)
        {
            return;
        }
        _updating = true;
        bool selected = !IsInput && d.Id == OutputState.SelectedId;
        bool disabled = OutputState.IsDisabled(d);
        bool on = OutputState.IsOn(d);
        bool inUse = d.IsOutput && on;
        _card.BorderBrush = ToneBrushes.Get(selected ? "ToneDeviceSelectedBorderBrush" : "ToneCardBorderBrush");
        // the texts stay readable; only the controls fade
        _nodeBox.Opacity = on ? 1 : 0.5;
        _name.Foreground = ToneBrushes.Get(on ? "ToneTextBrush" : "ToneLabelBrush");
        _name.Text = OutputState.ShortName(d);
        ToolTipService.SetToolTip(_name, d.Name);

        _meta.Inlines.Clear();
        string detail = disabled ? "Disabled in Windows" : OutputState.IsUnused(d) ? "Not used by Tone" : OutputState.Meta(d);
        if (inUse)
        {
            _meta.Inlines.Add(new Run { Text = "In use", Foreground = ToneBrushes.Get("ToneAccentBrush"), FontWeight = FontWeights.SemiBold });
            detail = detail.Length == 0 ? "" : " · " + detail;
        }
        _meta.Inlines.Add(new Run { Text = detail });

        _toggle.IsOn = on;
        int volume = App.Demo ? 70 : CoreAudio.GetVolume(d.Id) ?? 0;
        _node.Volume = on ? volume / 100.0 : 0;
        _node.IsActive = inUse;
        _glyph = IsInput ? MicGlyph : OutputState.Glyph(d);

        _use.Visibility = on && !inUse && !selected ? Visibility.Visible : Visibility.Collapsed;
        _useHere.Visibility = selected && !inUse ? Visibility.Visible : Visibility.Collapsed;
        _useHere.Content = on ? "Use this device" : "Turn on and use";
        _volumeRow.Visibility = selected && on ? Visibility.Visible : Visibility.Collapsed;
        _footer.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        if (selected && on)
        {
            _volume.Value = volume;
            _volumeValue.Text = volume.ToString();
        }

        int priority = OutputState.Outputs.Where(o => OutputState.IsOn(o)).ToList().FindIndex(o => o.Id == d.Id);
        _chipText.Text = priority < 0 ? "—" : (priority + 1).ToString();
        _chip.Visibility = IsInput ? Visibility.Collapsed : Visibility.Visible;

        var spoken = $"{d.Name}, {(inUse ? "in use" : on ? "on" : "off")}{(priority < 0 || IsInput ? "" : ", priority " + (priority + 1))}";
        var host = _host ?? this;
        AutomationProperties.SetName(host, spoken);
        AutomationProperties.SetAutomationId(host, (IsInput ? "input:" : "output:") + d.Id);
        AutomationProperties.SetName(_toggle, d.Name);
        AutomationProperties.SetName(_use, "Use");
        AutomationProperties.SetHelpText(_use, d.Name);
        AutomationProperties.SetAutomationId(_name, "name:" + d.Id);
        AutomationProperties.SetAutomationId(_meta, "meta:" + d.Id);
        AutomationProperties.SetAutomationId(_toggle, "switch:" + d.Id);
        AutomationProperties.SetAutomationId(_use, "use:" + d.Id);
        UpdateHover();
        _updating = false;
    }

    private void UpdateHover()
    {
        bool lit = _hover || _focus;
        _node.Glyph = _hover && !IsInput ? HandleGlyph : _glyph;
        // opacity, not visibility: nothing moves, and the button can still be reached by keyboard
        _chip.Opacity = lit ? 1 : 0;
        _use.Opacity = lit ? 1 : 0;
        _use.IsHitTestVisible = lit;
        _names.Margin = new Thickness(0, 0, lit && _use.Visibility == Visibility.Visible ? SlotWidth + CardSpacing : 0, 0);
        FitName();
        bool selected = !IsInput && Id == OutputState.SelectedId;
        _card.Background = ToneBrushes.Get(selected ? "ToneDeviceSelectedBrush" : _hover ? "ToneHoverBrush" : "ToneCardBrush");
    }

    // the number takes its room from the end of the name, and only while it shows
    private void FitName() => _name.MaxWidth = Math.Max(0,
        _names.ActualWidth - (_chip.Visibility == Visibility.Visible && _chip.Opacity > 0 ? ChipRoom : 0));

    private void OnToggled(object? sender, EventArgs e)
    {
        if (_updating || Id is not { } id)
        {
            return;
        }
        OutputState.SetEnabled(id, _toggle.IsOn);
    }
}
