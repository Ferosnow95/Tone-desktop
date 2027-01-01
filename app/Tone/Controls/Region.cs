using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Tone.Controls;

/// <summary>A part of the page that screen readers, and the layout checks, can find and measure.</summary>
public sealed partial class Region : UserControl
{
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
