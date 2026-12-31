using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Tone.Controls;

/// <summary>Segment tabs with 6px radius. Segments is a comma-separated list, for example "Flat,V,U,Custom".</summary>
public sealed partial class SegmentedControl : UserControl
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(string), typeof(SegmentedControl),
        new PropertyMetadata(string.Empty, (d, _) => ((SegmentedControl)d).Rebuild()));

    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex), typeof(int), typeof(SegmentedControl),
        new PropertyMetadata(0, (d, _) => ((SegmentedControl)d).UpdateChecked()));

    public SegmentedControl()
    {
        InitializeComponent();
        // 4 px around 28 px segments, the outermost of them the frame
        Height = Ui.ControlHeight;
    }

    public event EventHandler? SelectionChanged;

    public string Segments
    {
        get => (string)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    // keeps the control's name ("Curve", "This output") around its segments for screen readers
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(SegmentedControl owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override string GetClassNameCore() => nameof(SegmentedControl);
    }

    private void Rebuild()
    {
        Host.Children.Clear();
        Resources.TryGetValue("ToneSegment", out var found);
        var style = found as Style;
        var labels = Segments.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < labels.Length; i++)
        {
            var button = new ToggleButton { Content = labels[i], Style = style, Tag = i };
            // Checked, not Click: screen readers toggle a segment without clicking it
            button.Checked += OnSegmentChecked;
            button.Unchecked += OnSegmentUnchecked;
            Host.Children.Add(button);
        }
        UpdateChecked();
    }

    private void OnSegmentChecked(object sender, RoutedEventArgs e)
    {
        int index = (int)((ToggleButton)sender).Tag;
        if (index != SelectedIndex)
        {
            SelectedIndex = index;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // the chosen segment cannot be switched off
    private void OnSegmentUnchecked(object sender, RoutedEventArgs e)
    {
        var button = (ToggleButton)sender;
        if ((int)button.Tag == SelectedIndex)
        {
            button.IsChecked = true;
        }
    }

    private void UpdateChecked()
    {
        foreach (var child in Host.Children)
        {
            var button = (ToggleButton)child;
            button.IsChecked = (int)button.Tag == SelectedIndex;
        }
    }
}
