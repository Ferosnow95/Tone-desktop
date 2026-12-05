using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Tone;

/// <summary>Looks up Tone theme brushes from code, with hard-coded fallbacks that match Tokens.xaml.</summary>
internal static class ToneBrushes
{
    private static readonly Dictionary<string, (byte R, byte G, byte B)> Fallbacks = new()
    {
        ["ToneBaseBrush"] = (0x19, 0x18, 0x17),
        ["ToneShellBrush"] = (0x20, 0x1F, 0x1E),
        ["ToneBorderBrush"] = (0x2D, 0x2C, 0x29),
        ["ToneCardBrush"] = (0x29, 0x28, 0x26),
        ["ToneCardBorderBrush"] = (0x36, 0x35, 0x32),
        ["ToneRaisedBrush"] = (0x32, 0x31, 0x2E),
        ["ToneStrongBorderBrush"] = (0x43, 0x42, 0x3D),
        ["ToneTextBrush"] = (0xFA, 0xF9, 0xF5),
        ["ToneTextSecondaryBrush"] = (0xC2, 0xC0, 0xB6),
        ["ToneLabelBrush"] = (0x9C, 0x9A, 0x92),
        ["ToneValueBrush"] = (0xDE, 0xDC, 0xD1),
        ["ToneAccentBrush"] = (0x5B, 0x8D, 0xEF),
        ["ToneClippingBrush"] = (0xF8, 0x71, 0x71),
        ["ToneDividerBrush"] = (0x2C, 0x2B, 0x28),
        ["ToneLine3Brush"] = (0x3B, 0x3A, 0x36),
        ["TonePendingBrush"] = (0x9D, 0xB8, 0xE8),
        ["ToneSelectedBrush"] = (0x26, 0x2A, 0x31),
        ["ToneSelectedBorderBrush"] = (0x4A, 0x5F, 0x86),
        ["ToneDestructiveBrush"] = (0xD9, 0x3F, 0x45),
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

    /// <summary>A button style, or null (default button) if missing or not a Button style.</summary>
    public static Style? GetButton(string key) =>
        Get(key) is { } s && (s.TargetType == null || s.TargetType == typeof(Microsoft.UI.Xaml.Controls.Button)) ? s : null;
}
