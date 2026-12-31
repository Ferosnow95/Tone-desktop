using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Tone.Controls;

/// <summary>Small builders for Carbon-styled elements created in code.</summary>
public static class Ui
{
    /// <summary>The height of every one-line control.</summary>
    public static double ControlHeight => (double)Application.Current.Resources["ToneControlHeight"];

    /// <summary>A square button with only an icon, without a frame.</summary>
    public static Button IconButton(string glyph, string name, double size = 16)
    {
        var b = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = size, Foreground = ToneBrushes.Get("ToneTextSecondaryBrush") },
            Width = ControlHeight,
            Height = ControlHeight,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Background = ToneBrushes.Get("ToneTransparentBrush"),
            BorderThickness = new Thickness(0),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, name);
        ToolTipService.SetToolTip(b, name);
        return b;
    }

    public static TextBlock Text(string text, string style = "ToneBodyText") =>
        new() { Text = text, Style = ToneStyles.Get(style), TextTrimming = TextTrimming.CharacterEllipsis };

    public static TextBlock Label(string text) => Text(text, "ToneLabelText");

    public static TextBlock Value(string text) => Text(text, "ToneValueText");

    public static TextBlock Title(string text) => Text(text, "ToneCardTitleText");

    public static Border Divider() => new() { Height = 1, Background = ToneBrushes.Get("ToneDividerBrush") };

    /// <summary>A Carbon card: card fill, 1px line-2 border, 8px radius, 16px padding.</summary>
    public static Border Card(UIElement child, double padding = 16) => new()
    {
        Background = ToneBrushes.Get("ToneCardBrush"),
        BorderBrush = ToneBrushes.Get("ToneCardBorderBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(padding),
        Child = child,
    };

    /// <summary>Card with a title row (and optional right-aligned header content).</summary>
    public static Border TitledCard(string title, UIElement body, UIElement? header = null)
    {
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = Title(title);
        t.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(t);
        if (header != null)
        {
            Grid.SetColumn((FrameworkElement)header, 1);
            top.Children.Add(header);
        }
        return Card(new StackPanel { Spacing = 12, Children = { top, body } });
    }

    public static Button Primary(string text, RoutedEventHandler? click = null) => MakeButton(text, "TonePrimaryButton", click);

    public static Button Secondary(string text, RoutedEventHandler? click = null) => MakeButton(text, "ToneSecondaryButton", click);

    public static Button Destructive(string text, RoutedEventHandler? click = null) => MakeButton(text, "ToneDestructiveButton", click);

    private static Button MakeButton(string text, string style, RoutedEventHandler? click)
    {
        var b = new Button { Content = text, Style = ToneStyles.GetButton(style) };
        if (click != null)
        {
            b.Click += click;
        }
        return b;
    }

    /// <summary>Label on the left, control on the right.</summary>
    public static Grid Row(string label, UIElement control, string style = "ToneBodyText")
    {
        var g = new Grid { MinHeight = ControlHeight };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = Text(label, style);
        t.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(t);
        if (control is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
        }
        Grid.SetColumn((FrameworkElement)control, 1);
        g.Children.Add(control);
        return g;
    }

    /// <summary>Label, slider filling the middle, and a value text on the right.</summary>
    public static Grid SliderRow(string label, ToneSlider slider, TextBlock value, double labelWidth = 64)
    {
        var g = new Grid { ColumnSpacing = 10, MinHeight = ControlHeight };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        var t = Text(label);
        t.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(t);
        Grid.SetColumn(slider, 1);
        g.Children.Add(slider);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        value.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(value, 2);
        g.Children.Add(value);
        return g;
    }

    public static StackPanel Section(string label, params UIElement[] children)
    {
        var s = new StackPanel { Spacing = 10 };
        s.Children.Add(Label(label));
        foreach (var c in children)
        {
            s.Children.Add(c);
        }
        return s;
    }

    public static ComboBox Select(IEnumerable<string> items, int selected, double width = 170)
    {
        var c = new ComboBox { Width = width };
        foreach (var i in items)
        {
            c.Items.Add(i);
        }
        if (selected >= 0 && selected < c.Items.Count)
        {
            c.SelectedIndex = selected;
        }
        return c;
    }

    public static FontIcon Icon(string glyph, double size = 16, string brush = "ToneTextSecondaryBrush") =>
        new() { Glyph = glyph, FontSize = size, Foreground = ToneBrushes.Get(brush) };

    /// <summary>A polyline graph over a fixed-size canvas, with optional dashed reference.</summary>
    public static Canvas Graph(double width, double height, out Polyline line, out Polyline reference)
    {
        var canvas = new Canvas { Width = width, Height = height, Background = ToneBrushes.Get("ToneCardBrush") };
        for (int i = 1; i < 3; i++)
        {
            canvas.Children.Add(new Line { X1 = 0, X2 = width, Y1 = height * i / 3, Y2 = height * i / 3, Stroke = ToneBrushes.Get("ToneCardBorderBrush"), StrokeThickness = 1 });
            canvas.Children.Add(new Line { X1 = width * i / 3, X2 = width * i / 3, Y1 = 0, Y2 = height, Stroke = ToneBrushes.Get("ToneCardBorderBrush"), StrokeThickness = 1 });
        }
        canvas.Children.Add(new Line { X1 = 0, X2 = width, Y1 = height / 2, Y2 = height / 2, Stroke = ToneBrushes.Get("ToneStrongBorderBrush"), StrokeThickness = 1 });
        reference = new Polyline { Stroke = ToneBrushes.Get("ToneLabelBrush"), StrokeThickness = 1.5, StrokeDashArray = [3, 3] };
        line = new Polyline { Stroke = ToneBrushes.Get("ToneAccentBrush"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        canvas.Children.Add(reference);
        canvas.Children.Add(line);
        return canvas;
    }

    public static void Plot(Polyline line, IReadOnlyList<float> values, double width, double height, float range)
    {
        var pts = new PointCollection();
        for (int i = 0; i < values.Count; i++)
        {
            double x = values.Count == 1 ? 0 : width * i / (values.Count - 1);
            double y = height / 2 - values[i] / range * (height / 2);
            pts.Add(new Windows.Foundation.Point(x, Math.Clamp(y, 1, height - 1)));
        }
        line.Points = pts;
    }
}
