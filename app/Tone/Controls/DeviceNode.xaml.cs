using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Tone.Controls;

public sealed partial class DeviceNode : UserControl
{
    private const double Size = 56;
    private const double Inset = 2 + 1.5; // Track margin plus half the stroke
    private const double Radius = Size / 2 - Inset;

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(DeviceNode),
        new PropertyMetadata("", (d, _) => ((DeviceNode)d).Update()));

    public static readonly DependencyProperty ShowRingProperty = DependencyProperty.Register(
        nameof(ShowRing), typeof(bool), typeof(DeviceNode),
        new PropertyMetadata(false, (d, _) => ((DeviceNode)d).Update()));

    public static readonly DependencyProperty VolumeProperty = DependencyProperty.Register(
        nameof(Volume), typeof(double), typeof(DeviceNode),
        new PropertyMetadata(0.0, (d, _) => ((DeviceNode)d).Update()));

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(DeviceNode),
        new PropertyMetadata(false, (d, _) => ((DeviceNode)d).Update()));

    public DeviceNode()
    {
        InitializeComponent();
        Update();
    }

    /// <summary>Icon glyph from Segoe Fluent Icons.</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public bool ShowRing
    {
        get => (bool)GetValue(ShowRingProperty);
        set => SetValue(ShowRingProperty, value);
    }

    /// <summary>Volume from 0 to 1, drawn as the ring.</summary>
    public double Volume
    {
        get => (double)GetValue(VolumeProperty);
        set => SetValue(VolumeProperty, value);
    }

    /// <summary>Active output: the ring uses the accent colour.</summary>
    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    private void Update()
    {
        Icon.Glyph = Glyph;
        var visibility = ShowRing ? Visibility.Visible : Visibility.Collapsed;
        Track.Visibility = visibility;
        Arc.Visibility = visibility;

        var res = Application.Current.Resources;
        Arc.Stroke = (Brush)res[IsActive ? "ToneAccentBrush" : "ToneTextSecondaryBrush"];

        double fraction = Math.Clamp(Volume, 0.0, 0.9999);
        double angle = fraction * 2 * Math.PI;
        double c = Size / 2;
        var end = new Windows.Foundation.Point(c + Radius * Math.Sin(angle), c - Radius * Math.Cos(angle));

        var figure = new PathFigure { StartPoint = new Windows.Foundation.Point(c, c - Radius), IsClosed = false };
        if (fraction > 0)
        {
            figure.Segments.Add(new ArcSegment
            {
                Point = end,
                Size = new Windows.Foundation.Size(Radius, Radius),
                SweepDirection = SweepDirection.Clockwise,
                IsLargeArc = angle > Math.PI,
            });
        }
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        Arc.Data = geometry;
    }
}
