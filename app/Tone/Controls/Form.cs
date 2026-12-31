using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Tone.Controls;

/// <summary>The rows of a details column or a dialog.</summary>
public sealed class Form
{
    public StackPanel Panel { get; } = new() { Spacing = 14 };

    public T Add<T>(T element) where T : UIElement
    {
        Panel.Children.Add(element);
        return element;
    }

    /// <summary>Label and value on one line, the slider under them.</summary>
    public ToneSlider Slider(string label, double min, double max, double step, double value, Func<double, string> format, Action<double> set)
    {
        var shown = Ui.Value(format(value));
        // the range goes in before the value, which would otherwise be clamped to the default one
        var slider = new ToneSlider { Minimum = min, Maximum = max, StepFrequency = step, Value = value };
        AutomationProperties.SetName(slider.Slider, label);
        slider.ValueChanged += (_, e) =>
        {
            shown.Text = format(e.NewValue);
            set(e.NewValue);
        };
        var head = Ui.Row(label, shown);
        head.MinHeight = 0;
        Add(new StackPanel { Spacing = 2, Children = { head, slider } });
        return slider;
    }

    public void Segment(string name, IReadOnlyList<string> items, int selected, Action<int> set)
    {
        var s = new SegmentedControl { Segments = string.Join(",", items), SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(s, name);
        s.SelectionChanged += (_, _) => set(s.SelectedIndex);
        Add(s);
    }

    public ComboBox Combo(string label, IReadOnlyList<string> items, int selected, Action<int> set)
    {
        var c = Ui.Select(items, selected);
        c.Width = double.NaN;
        c.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(c, label);
        c.SelectionChanged += (_, _) =>
        {
            if (c.SelectedIndex >= 0)
            {
                set(c.SelectedIndex);
            }
        };
        Add(new StackPanel { Spacing = 6, Children = { Ui.Text(label), c } });
        return c;
    }

    public ToneToggle Switch(string label, bool on, Action<bool> set)
    {
        var t = new ToneToggle { IsOn = on };
        AutomationProperties.SetName(t, label);
        t.Toggled += (_, _) => set(t.IsOn);
        Add(Ui.Row(label, t));
        return t;
    }

    public TextBlock Note(string text, string brush = "ToneLabelBrush")
    {
        var t = Ui.Label(text);
        t.TextWrapping = TextWrapping.Wrap;
        t.Foreground = ToneBrushes.Get(brush);
        return Add(t);
    }

    /// <summary>A failure line; nothing when there is none.</summary>
    public void Warn(string? text)
    {
        if (!string.IsNullOrEmpty(text))
        {
            Note(text, "ToneWarningBrush");
        }
    }

    public void Buttons(params (string Text, Action Click)[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var (text, click) in buttons)
        {
            row.Children.Add(Ui.Secondary(text, (_, _) => click()));
        }
        Add(row);
    }

    public void Divider() => Add(Ui.Divider());

    /// <summary>A row that can be clicked and reached with the keyboard.</summary>
    public static Button RowButton(UIElement content, Action click, string name)
    {
        var b = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = ToneBrushes.Get("ToneTransparentBrush"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 6, 8, 6),
            CornerRadius = new CornerRadius(6),
        };
        b.Click += (_, _) => click();
        AutomationProperties.SetName(b, name);
        return b;
    }

    /// <summary>
    /// A button as large as the card it lies in. It paints nothing itself, so the card shows the hover and pressed
    /// wash over all of it; the focus ring goes around the whole card.
    /// </summary>
    public static Button CardButton(UIElement content, Action click, string name)
    {
        var b = RowButton(content, click, name);
        b.Template = (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>" +
            "<Border Background='Transparent' CornerRadius='{TemplateBinding CornerRadius}'><ContentPresenter Content='{TemplateBinding Content}' " +
            "Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/></Border></ControlTemplate>");
        b.UseSystemFocusVisuals = true;
        b.CornerRadius = new CornerRadius(7);
        b.VerticalAlignment = VerticalAlignment.Stretch;
        return b;
    }

    /// <summary>The wash of a card with a <see cref="CardButton"/> in it, following the pointer over the card.</summary>
    public static Border Wash(Border card)
    {
        var wash = new Border { CornerRadius = new CornerRadius(7), IsHitTestVisible = false };
        var over = false;
        void Paint(bool pressed) => wash.Background = ToneBrushes.Get(!over ? "ToneTransparentBrush" : pressed ? "TonePressedWashBrush" : "ToneHoverWashBrush");
        card.PointerEntered += (_, _) => { over = true; Paint(false); };
        card.PointerExited += (_, _) => { over = false; Paint(false); };
        card.PointerCanceled += (_, _) => { over = false; Paint(false); };
        // the button inside handles these
        card.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Paint(true)), true);
        card.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Paint(false)), true);
        return wash;
    }

    /// <summary>Two lines: a name and what there is to say about it.</summary>
    public static StackPanel Lines(string title, string? sub)
    {
        var t = Ui.Text(title);
        t.Foreground = ToneBrushes.Get("ToneTextBrush");
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { t } };
        if (!string.IsNullOrEmpty(sub))
        {
            s.Children.Add(Ui.Label(sub));
        }
        return s;
    }

    /// <summary>Content on the left, controls on the right.</summary>
    public static Grid Split(UIElement left, params UIElement[] right)
    {
        var g = new Grid { ColumnSpacing = 8 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(left);
        foreach (var r in right)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var fe = (FrameworkElement)r;
            fe.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(fe, g.ColumnDefinitions.Count - 1);
            g.Children.Add(fe);
        }
        return g;
    }
}
