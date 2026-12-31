using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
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

    // without a peer the switch is missing for screen readers and other automation
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(ToneToggle owner) : FrameworkElementAutomationPeer(owner), IToggleProvider
    {
        protected override string GetClassNameCore() => nameof(ToneToggle);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override bool IsControlElementCore() => true;
        protected override object GetPatternCore(PatternInterface pattern) => pattern == PatternInterface.Toggle ? this : base.GetPatternCore(pattern);
        public ToggleState ToggleState => owner.IsOn ? ToggleState.On : ToggleState.Off;
        public void Toggle()
        {
            if (!owner.IsEnabled)
            {
                throw new Microsoft.UI.Xaml.Automation.ElementNotEnabledException();
            }
            owner.Flip();
        }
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
        Track.Background = ToneBrushes.Get(IsOn ? "ToneTextBrush" : "ToneRaisedBrush");
        Track.BorderBrush = ToneBrushes.Get(IsOn ? "ToneTextBrush" : "ToneStrongBorderBrush");
        Knob.Background = ToneBrushes.Get(IsOn ? "ToneBaseBrush" : "ToneLabelBrush");
        Knob.HorizontalAlignment = IsOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Opacity = IsEnabled ? 1 : 0.4;
        if (FrameworkElementAutomationPeer.FromElement(this) is { } peer)
        {
            var (was, now) = IsOn ? (ToggleState.Off, ToggleState.On) : (ToggleState.On, ToggleState.Off);
            peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, was, now);
        }
    }
}
