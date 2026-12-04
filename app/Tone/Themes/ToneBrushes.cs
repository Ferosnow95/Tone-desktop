using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Tone;

/// <summary>Looks up Tone theme brushes from code, with hard-coded fallbacks that match Tokens.xaml.</summary>
internal static class ToneBrushes
{
    private static readonly Dictionary<string, (byte R, byte G, byte B)> Fallbacks = new()
    {
        ["ToneBaseBrush"] = (0x1F, 0x1E, 0x1D),
        ["ToneShellBrush"] = (0x26, 0x26, 0x24),
        ["ToneBorderBrush"] = (0x34, 0x33, 0x2F),
        ["ToneCardBrush"] = (0x30, 0x30, 0x2E),
        ["ToneCardBorderBrush"] = (0x3E, 0x3D, 0x39),
        ["ToneRaisedBrush"] = (0x3A, 0x39, 0x35),
        ["ToneStrongBorderBrush"] = (0x4A, 0x49, 0x43),
        ["ToneTextBrush"] = (0xFA, 0xF9, 0xF5),
        ["ToneTextSecondaryBrush"] = (0xC2, 0xC0, 0xB6),
        ["ToneLabelBrush"] = (0x9C, 0x9A, 0x92),
        ["ToneValueBrush"] = (0xDE, 0xDC, 0xD1),
        ["ToneAccentBrush"] = (0xD9, 0x77, 0x57),
        ["ToneClippingBrush"] = (0xF8, 0x71, 0x71),
    };

    public static Brush Get(string key)
    {
        if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush)
        {
            return brush;
        }
        var (r, g, b) = Fallbacks.TryGetValue(key, out var c) ? c : ((byte)0xFA, (byte)0xF9, (byte)0xF5);
        return new SolidColorBrush(ColorHelper.FromArgb(0xFF, r, g, b));
    }
}

/// <summary>Looks up Tone styles from code; returns null (framework default) if a style is missing.</summary>
internal static class ToneStyles
{
    public static Style? Get(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) ? value as Style : null;
}
