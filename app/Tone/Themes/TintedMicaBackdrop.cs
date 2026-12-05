using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Tone;

/// <summary>Mica backdrop tinted with the Tone base colour (#191817).</summary>
internal sealed partial class TintedMicaBackdrop : SystemBackdrop
{
    private MicaController? _controller;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);

        _controller = new MicaController
        {
            TintColor = Windows.UI.Color.FromArgb(0xFF, 0x19, 0x18, 0x17),
            TintOpacity = 0.9f,
            LuminosityOpacity = 0.9f,
        };
        var configuration = GetDefaultSystemBackdropConfiguration(connectedTarget, xamlRoot);
        configuration.Theme = SystemBackdropTheme.Dark;
        _controller.SetSystemBackdropConfiguration(configuration);
        _controller.AddSystemBackdropTarget(connectedTarget);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);
        _controller?.RemoveSystemBackdropTarget(disconnectedTarget);
        _controller?.Dispose();
        _controller = null;
    }
}
