using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Tone.Controls;

public sealed partial class ToneToggle : UserControl
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn), typeof(bool), typeof(ToneToggle),
        new PropertyMetadata(false, (d, _) => ((ToneToggle)d).UpdateVisuals()));

    public ToneToggle()
    {
        InitializeComponent();
        UpdateVisuals();
    }

    public event EventHandler? Toggled;

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    private void OnTapped(object sender, TappedRoutedEventArgs e) => Flip();

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Space or VirtualKey.Enter)
        {
            Flip();
            e.Handled = true;
        }
    }

    private void Flip()
    {
        if (IsEnabled)
        {
            IsOn = !IsOn;
            Toggled?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateVisuals()
    {
        var res = Application.Current.Resources;
        Track.Background = (Microsoft.UI.Xaml.Media.Brush)res[IsOn ? "ToneTextBrush" : "ToneRaisedBrush"];
        Track.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)res[IsOn ? "ToneTextBrush" : "ToneStrongBorderBrush"];
        Knob.Background = (Microsoft.UI.Xaml.Media.Brush)res[IsOn ? "ToneBaseBrush" : "ToneLabelBrush"];
        Knob.HorizontalAlignment = IsOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Opacity = IsEnabled ? 1 : 0.4;
    }
}
