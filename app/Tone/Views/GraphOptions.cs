using Microsoft.UI.Xaml;
using Tone.Controls;
using Tone.Core;
using Tone.Services;

namespace Tone.Views;

/// <summary>Graph and visualizer options, shared by the graph, Monitor and Settings.</summary>
internal static class GraphOptions
{
    public static Microsoft.UI.Xaml.Controls.StackPanel Build(double width)
    {
        var f = new Form();
        f.Panel.Width = width;
        f.Segment("Spectrum", UiSettings.SpectrumStyles, Live.Ui.SpectrumStyle, i => Live.SetUi(u => u with { SpectrumStyle = i }));
        f.Switch("In front of the curve", Live.Ui.SpectrumOver, on => Live.SetUi(u => u with { SpectrumOver = on }));
        f.Switch("Hold peaks", Live.Ui.PeakHold, on => Live.SetUi(u => u with { PeakHold = on }));
        f.Slider("Speed", 1, 10, 1, Live.Ui.SpectrumSpeed, v => $"{v:0}", v => Live.SetUi(u => u with { SpectrumSpeed = (int)v }));
        return f.Panel;
    }

    public static void Visualizer(Form f)
    {
        f.Segment("Shape", HeroShapes.Names, Live.Ui.Hero, i => Live.SetUi(u => u with { Hero = i }));
        f.Segment("Motion", ["Subtle", "Normal", "Lively"], Live.Ui.Motion, i => Live.SetUi(u => u with { Motion = i }));
        f.Slider("Speed", 0.5, 1.5, 0.05, Live.Ui.Speed, v => $"{v * 100:0}%", v => Live.SetUi(u => u with { Speed = (float)v }));
        f.Slider("Size", 0.6, 1, 0.05, Live.Ui.Size, v => $"{v * 100:0}%", v => Live.SetUi(u => u with { Size = (float)v }));
        f.Switch("Reduce motion", Live.Ui.ReduceMotion, on => Live.SetUi(u => u with { ReduceMotion = on }));
    }
}
