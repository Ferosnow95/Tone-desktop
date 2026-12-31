using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tone.Core;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Views;

namespace Tone.Services;

/// <summary>Fixed data for <c>--demo page</c>: every page and dialog without audio, for screenshots.</summary>
public static class Demo
{
    public static List<AutoEqEntry> AutoEqList { get; } =
    [
        new("Sennheiser HD 600", "oratory1990/over-ear/Sennheiser%20HD%20600", "oratory1990", "over-ear", ""),
        new("Sennheiser HD 650", "oratory1990/over-ear/Sennheiser%20HD%20650", "oratory1990", "over-ear", ""),
        new("Sony WH-1000XM4", "oratory1990/over-ear/Sony%20WH-1000XM4", "oratory1990", "over-ear", ""),
        new("Sony WH-1000XM5", "Rtings/over-ear/Sony%20WH-1000XM5", "Rtings", "over-ear", ""),
        new("Sony WF-1000XM5", "crinacle/in-ear/Sony%20WF-1000XM5", "crinacle", "in-ear", ""),
        new("Moondrop Aria", "crinacle/in-ear/Moondrop%20Aria", "crinacle", "in-ear", ""),
    ];

    /// <summary>Before the window exists: settings go to a throwaway folder (<see cref="Settings.DemoFolder"/>).</summary>
    public static void Prepare() => SessionHost.Init();

    /// <summary>What a meter reset does with a running session.</summary>
    public static void ResetMeters()
    {
        if (Live.State is { } s) Live.SetState(s with { Meters = s.Meters with { ExcessDb = 0, Clip = [false, false] } });
    }

    public static void Load(MainWindow window, string page)
    {
        const int plays = NativeMethods.DeviceConnected | NativeMethods.DeviceOutput;
        const int idle = NativeMethods.DeviceConnected;
        OutputState.LoadDemo(
        [
            new DeviceInfo("demo.1", "Headphones (WH-1000XM4)", "Headphones", plays),
            new DeviceInfo("demo.2", "Odyssey G95SC (NVIDIA High Definition Audio)", "DigitalAudioDisplayDevice", idle),
            new DeviceInfo("demo.3", "Desk speakers (USB DAC)", "Speakers", idle),
            new DeviceInfo("demo.4", "Speakers (Steam Streaming Speakers)", "Speakers", idle),
        ], ["demo.4"]);
        Fill(page);
        window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Show(window, page));
    }

    private static void Fill(string page)
    {
        var route = Live.Route;
        Live.Store.SaveAutoEq(route.Key, route.Name, new AutoEqProfile("Sony WH-1000XM4", "oratory1990", AutoEqList[2].Path, -5.5f,
            new ParamFilter[]
            {
                new(FilterType.Lsc, 105, 4.5f, 0.7f),
                new(FilterType.Pk, 210, -2.8f, 0.9f),
                new(FilterType.Pk, 2300, 3.1f, 1.8f),
                new(FilterType.Pk, 5600, -3.4f, 3f),
                new(FilterType.Hsc, 10000, -2f, 0.7f),
            }.ToEqList()));
        Live.Reload();
        var scripts = Live.Repo.Scripts().Where(s => !s.Hidden && s.Id != LiveProgConfig.DepthId).Take(2).ToList();
        Live.Edit(p =>
        {
            p = CardState.Set("comp", p.With(Toggle.Autoeq, true).With(Toggle.Bass, true).With(Toggle.Reverb, true), true);
            var live = p.Fx.LiveProg;
            foreach (var s in scripts) live = live.Add(s.Id);
            return p with { Tone = p.Tone with { Shape = EqShape.Custom }, Fx = p.Fx with { LiveProg = live } };
        });

        var spectrum = new float[Tone.Core.SpectrumBands.Count];
        for (var i = 0; i < spectrum.Length; i++)
        {
            var x = i / (float)spectrum.Length;
            spectrum[i] = Math.Clamp(0.75f - 0.55f * x + 0.14f * MathF.Sin(i * 0.9f), 0f, 1f);
        }
        var meters = new MeterSnapshot([-12f, -13f], [1.2f, -0.6f], [-1.1f, -2f], [1.8f, -0.4f], [true, false], -2.4f, 0, 1.8f);
        Live.SetState(new SessionState(route, Live.Profile, new ChainInfo(48000, page == "surround" ? 8 : 2, true, false, false, 0, 3.4f, 400, 2208),
            meters, 2.4f, new DoseSnapshot(18, 7, 52, 68), 68, 0, spectrum, [], null, null, null));
    }

    private static async void Show(MainWindow window, string page)
    {
        try
        {
            switch (page)
            {
                case "settings": window.ShowSettings(); return;
                case "diagnostics": window.ShowSettings()?.ShowDiagnostics(); return;
                case "licences": window.ShowSettings(); break;
                // one of the user's own, to show how the list marks it
                case "presets": Presets.SaveFrom("Evening"); break;
                case "multiband": EffectsPage.Open(2, "compander"); break;
                case "effects-space": EffectsPage.Open(1, "reverb"); break;
                case "effects-dynamics": EffectsPage.Open(2, "preamp"); break;
                case "styles": EffectsPage.Open(1, "style"); break;
                case "ir": EffectsPage.Open(1, "convolver"); break;
                case "reorder": EffectsPage.Open(2, "scripts"); break;
                case "parametric": EffectsPage.Open(0, "parametric"); break;
            }
            if (page != "licences")
            {
                // the window opened on Effects already, so build it again on the wanted card
                window.ShowSettings();
                window.ShowEffects();
            }
            // dialogs need the page on screen
            await Task.Delay(1200);
            switch (page)
            {
                case "presets": (window.PageContent as EffectsPage)?.ShowPresets(); break;
                case "autoeq": Pickers.AutoEq(); break;
                case "editor": Pickers.EditAutoEq(); break;
                case "ddc": Pickers.Ddc(); break;
                case "ir": Pickers.Impulses(); break;
                case "scripts": Pickers.Scripts(_ => { }); break;
                case "hearing": HearingTest.Show(); break;
                case "licences": SettingsPage.Licences(); break;
                case "copy": (window.PageContent as EffectsPage)?.ShowCopyMenu(); break;
                case "mini": new Shell.QuickWindow(true).ShowMini(); break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Demo page " + page, ex);
        }
    }
}
