using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Tone.Controls;
using Tone.Core;
using Tone.Services;

namespace Tone.Views;

/// <summary>One effect: its switch (if it has one), what its card says while on, and its details.</summary>
internal sealed record Effect(
    string Id, string Title, string? About, Action<Form> Details,
    Func<bool>? IsOn = null, Action<bool>? Set = null, Func<string?>? Value = null, Func<string?>? Trouble = null);

/// <summary>Texts, ranges, steps and number formats follow the phone app.</summary>
internal static class Effects
{
    public static readonly string[] Groups = ["Tone", "Space", "Dynamics"];

    /// <summary>The delay the multiband compander adds, as the engine measured it; null before the engine runs.</summary>
    private static int? CompanderDelayMs => Live.State?.Chain is { CompanderFrames: > 0 } c ? (int)Math.Round(c.CompanderFrames * 1000.0 / c.Rate) : null;

    private static Profile P => Live.Profile;
    private static ToneConfig T => P.Tone;
    private static Switches Sw => P.Switches;
    private static EffectsConfig Fx => P.Fx;
    private static CaptureFx Cap => P.Capture;
    private static SpaceConfig S => P.Space;
    private static bool Headphones => Live.Cls == DeviceClass.Headphones;

    private static void Tone(Func<ToneConfig, ToneConfig> f, bool rebuild = false) => Live.Edit(p => p with { Tone = f(p.Tone) }, rebuild);
    private static void SetFx(Func<EffectsConfig, EffectsConfig> f, bool rebuild = false) => Live.Edit(p => p with { Fx = f(p.Fx) }, rebuild);
    private static void SetCapture(Func<CaptureFx, CaptureFx> f, bool rebuild = false) => Live.Edit(p => p with { Capture = f(p.Capture) }, rebuild);
    private static void Space(Func<SpaceConfig, SpaceConfig> f, bool rebuild = false) => Live.Edit(p => p with { Space = f(p.Space) }, rebuild);
    private static void Switch(Func<Switches, Switches> f) => Live.Edit(p => p with { Switches = f(p.Switches) });
    private static void Flip(Toggle t, bool on) => Live.Edit(p => p.With(t, on));

    private static Effect Toggled(string id, string title, string? about, Toggle t, Func<string?> value, Action<Form> details, Func<string?>? trouble = null) =>
        new(id, title, about, details,
            CardState.Cards.Contains(id) ? CardOn(id) : () => P.IsOn(t),
            CardState.Cards.Contains(id) ? CardSet(id) : on => Flip(t, on), value, trouble);

    private static Func<bool> CardOn(string id) => () => CardState.IsOn(id, P, Live.AutoEq != null, Live.Ddc != null);

    /// <summary>Switching a card on gives it something to do: a moderate amount, or the picker for what it lacks.</summary>
    private static Action<bool> CardSet(string id) => on =>
    {
        var pick = on && CardState.NeedsPick(id, P, Live.AutoEq != null, Live.Ddc != null);
        Live.Edit(p => CardState.Set(id, p, on));
        if (!pick) return;
        if (id == "ddc") Pickers.Ddc();
        else if (id == "convolver") Pickers.Impulses();
        else if (id == "autoeq" && Headphones) Pickers.AutoEq();
    };

    public static IReadOnlyList<Effect> Of(int group) => group switch { 0 => ToneGroup, 1 => SpaceGroup, _ => DynamicsGroup };

    private static readonly IReadOnlyList<Effect> ToneGroup =
    [
        new("parametric", "Parametric EQ", "Exact filters of your own, added to the curve.", Parametric,
            () => Fx.Parametric.On, SetParametric, () => $"{Fx.Parametric.Bands.Count} {(Fx.Parametric.Bands.Count == 1 ? "band" : "bands")}",
            () => Live.Trouble(FxId.Parametric)),
        Toggled("bass", "Bass", "Lifts everything below the shelf.", Toggle.Bass, () => Fmt.Db1(EqMath.BassDb(T.Bass)), f =>
        {
            f.Slider("Boost", 0, 10, 0.1, T.Bass / 10.0, v => Fmt.Db1((float)v), v => Tone(t => t with { Bass = J.Round((float)v * 10) }));
            f.Slider("Shelf frequency", Layers.BassFreqMin, Layers.BassFreqMax, 5, T.BassFreq, v => $"{v:0} Hz", v => Tone(t => t with { BassFreq = (int)v }));
        }),
        new("vbass", "Virtual bass", "Adds harmonics of the deepest notes, so small headphones seem to reach lower.", f =>
            {
                var c = Fx.VirtualBass;
                f.Slider("Strength", 0, 100, 1, c.Strength, v => $"{v:0}%", v => SetFx(x => x with { VirtualBass = x.VirtualBass with { Strength = (int)v } }));
                f.Slider("Cutoff", VirtualBassConfig.CutMin, VirtualBassConfig.CutMax, 1, c.CutoffHz, v => $"{v:0} Hz",
                    v => SetFx(x => x with { VirtualBass = x.VirtualBass with { CutoffHz = (int)v } }));
                if (Sw.DynBassOn && T.DynBass > 0) f.Note("Dynamic bass is also on; the two add up.", "ToneTextSecondaryBrush");
            },
            CardOn("vbass"), CardSet("vbass"),
            () => $"{Fx.VirtualBass.Strength}%", () => Live.Trouble(FxId.VirtualBass)),
        Toggled("loudness", "Loudness", null, Toggle.Loudness, () => Fmt.Db1(EqMath.LoudnessDb(T.Loudness)), f =>
            f.Slider("Boost", 0, 10, 0.1, T.Loudness / 10.0, v => Fmt.Db1((float)v), v => Tone(t => t with { Loudness = J.Round((float)v * 10) }))),
        new("dynloud", "Adaptive loudness", "Gives back the bass and treble that quiet listening loses.", f =>
            {
                var c = Fx.Loudness;
                f.Slider("Strength", 0, 100, 1, c.Strength, v => $"{v:0}%", v => SetFx(x => x with { Loudness = x.Loudness with { Strength = (int)v } }));
                f.Slider("Flat at", DynLoudnessConfig.RefMin, DynLoudnessConfig.RefMax, 1, c.ReferenceDb, v => $"{v:0} dB",
                    v => SetFx(x => x with { Loudness = x.Loudness with { ReferenceDb = (int)v } }));
                if (Sw.LoudnessOn && T.Loudness > 0) f.Note("Loudness is also on; you may want only one of them.", "ToneTextSecondaryBrush");
            },
            () => Fx.Loudness.On, on => SetFx(x => x with { Loudness = x.Loudness with { On = on } }, true),
            () => $"{Fx.Loudness.Strength}%", () => Live.Trouble(FxId.DynLoudness)),
        new("balance", "Balance", null, f =>
            f.Slider("Balance", -100, 100, 1, T.Balance, v => Fmt.Balance((int)v), v => Tone(t => t with { Balance = Math.Abs(v) < 4 ? 0 : (int)v })),
            Value: () => Fmt.Balance(T.Balance)),
        Toggled("autoeq", "AutoEQ", "Correction measured for your headphones, saved for this output.", Toggle.Autoeq,
            () => Live.AutoEq?.Profile.Label, AutoEq),
        new("target", "Target and tilt", null, f =>
            {
                var targets = Enum.GetValues<TargetCurve>();
                f.Combo("Target curve", targets.Select(t => t.Label()).ToList(), Array.IndexOf(targets, T.Target), i => Tone(t => t with { Target = targets[i] }, true));
                f.Slider("Bass tilt", -Layers.TiltMax, Layers.TiltMax, 0.5, T.BassTilt, v => Fmt.Db1((float)v), v => Tone(t => t with { BassTilt = (float)v }));
                f.Slider("Treble tilt", -Layers.TiltMax, Layers.TiltMax, 0.5, T.TrebleTilt, v => Fmt.Db1((float)v), v => Tone(t => t with { TrebleTilt = (float)v }));
                if (T.Target != TargetCurve.Off && Headphones && Sw.AutoEqOn && Live.AutoEq != null)
                    f.Note("AutoEQ profiles already aim for Harman, so only the difference is added.");
            },
            Value: () => T.Target == TargetCurve.Off && T.BassTilt == 0 && T.TrebleTilt == 0 ? "Off"
                : string.Join(", ", new[] { T.Target == TargetCurve.Off ? null : T.Target.Label(), T.BassTilt != 0 || T.TrebleTilt != 0 ? "tilted" : null }.OfType<string>())),
        Toggled("ddc", "DDC", "ViPER .vdc headphone corrections.", Toggle.Ddc, () => Live.Ddc?.Data.Name ?? "No file", Ddc,
            () => Live.Trouble(FxId.Ddc)),
        new("hearing", "Hearing match", "Evens out what each ear hears. A listening aid, not a medical test.", Hearing,
            () => Fx.Hearing.On, on => SetFx(x => x with { Hearing = x.Hearing with { On = on } }, true),
            () => !Headphones ? "Headphones only" : Live.Repo.HearingFor(Live.Route.Key) == null ? "No test" : $"{Fx.Hearing.Strength}%",
            () => Live.Trouble(FxId.Hearing)),
    ];

    private static readonly IReadOnlyList<Effect> SpaceGroup =
    [
        new("style", "Style", "One tap sets the room, the virtualizer and a few tone settings together.", f =>
            {
                foreach (var style in EffectStyle.All)
                {
                    var use = Ui.Secondary(P.Style == style.Id ? "In use" : "Use", (_, _) => Live.Edit(p => style.Apply(p) with { Style = style.Id }));
                    AutomationProperties.SetName(use, "Use " + style.Label);
                    f.Add(Form.Split(Form.Lines(style.Label, style.Blurb), use));
                }
            },
            Value: () => P.StyleLabel),
        Toggled("reverb", "Reverb", "A room around the music.", Toggle.Reverb,
            () => Fx.Reverb.UseEngine ? EffectsConfig.EngineReverbs.FirstOrDefault(r => r.Id == Fx.Reverb.Preset).Name : $"{S.Room.Label()} · {S.Amount}%",
            Reverb, () => Live.Trouble(FxId.EngineReverb) ?? (Live.SelectedPlays ? Live.State?.SessionNote : null)),
        Toggled("virtualizer", "Virtualizer", "Places left and right in front of you, like speakers.", Toggle.Virtualizer,
            () => $"{S.VirtMode.Label()} · {Fmt.Pct(S.VirtStrength)}", f =>
            {
                var modes = Enum.GetValues<VirtMode>();
                f.Segment("Mode", modes.Select(m => m.Label()).ToList(), (int)S.VirtMode, i => Space(s => s.Custom() with { VirtMode = modes[i] }, true));
                f.Slider("Strength", 0, 100, 1, S.VirtStrength * 100, v => $"{v:0}%", v => Space(s => s.Custom() with { VirtStrength = (float)v / 100 }));
                if (!Headphones) f.Note("The virtualizer works on headphones only.");
            }, () => Live.SelectedPlays && S.VirtMode != VirtMode.Off ? Live.State?.SessionNote : null),
        new("depth", "Depth surround", "Depth and width from short cross-delays.", f => ScriptParams(f, LiveProgConfig.DepthId),
            () => Fx.LiveProg.DepthOn, on => SetFx(x => x with { LiveProg = x.LiveProg.Depth(on) }, true),
            () => Live.Repo.Params(LiveProgConfig.DepthId, Values(LiveProgConfig.DepthId)) is [var p, ..] ? Shown(p, p.Value) : null,
            () => Live.ScriptTrouble(LiveProgConfig.DepthId)),
        new("crossfeed", "Crossfeed", "Lets each ear hear a little of the other side.", f =>
                f.Combo("Mode", CaptureFx.CrossfeedModes, Cap.CrossfeedMode, i => SetCapture(c => c with { CrossfeedMode = i }, true)),
            () => Sw.Crossfeed, on => Switch(s => s with { Crossfeed = on }), () => CaptureFx.CrossfeedModes.ElementAtOrDefault(Cap.CrossfeedMode)),
        new("widen", "Stereo widening", null, f =>
                f.Slider("Width", 0, 100, 1, Cap.Widen, v => $"{v:0}%", v => SetCapture(c => c with { Widen = (int)v })),
            () => Sw.Widen, on => Switch(s => s with { Widen = on }), () => $"{Cap.Widen}%"),
        new("convolver", "Convolver", "Runs the sound through a recorded space.", Convolver,
            CardOn("convolver"), CardSet("convolver"),
            () => Cap.ConvolverFile.Length == 0 ? "None" : Convolvers.Label(Cap.ConvolverFile),
            () => Live.SelectedPlays && Live.State?.ConvolverError is { } e ? "Failed: " + e : Live.Trouble(FxId.Convolver)),
    ];

    private static readonly IReadOnlyList<Effect> DynamicsGroup =
    [
        new("preamp", "Preamp", "Turns the sound down before the effects, so that boosts do not clip.", f =>
                f.Slider("Level", -30, 0, 0.5, Cap.TrimDb, v => Fmt.Db1((float)v), v => SetCapture(c => c.WithTrim((float)v))),
            () => Cap.TrimOn, on => SetCapture(c => c with { TrimOn = on }, true), () => Fmt.Db1(Cap.TrimDb)),
        Toggled("comp", "Compressor", "Evens out loud and quiet.", Toggle.Comp,
            () => T.Night ? "Night mode" : $"{T.Dynamics}%", f =>
            {
                f.Slider("Compression", 0, 100, 1, T.Dynamics, v => $"{v:0}%", v => Tone(t => t with { Dynamics = (int)v }));
                f.Switch("Night mode", T.Night, on => Tone(t => t with { Night = on }, true));
                f.Note("Night mode lifts quiet parts and holds peaks down.");
                if (Fx.Compander.On && Fx.Compander.Gains.Any(g => g != 0)) f.Note("The compander is also on; together they can sound flat.", "ToneTextSecondaryBrush");
            }),
        new("compander", "Compander", "Seven bands: below zero evens a band out, above zero adds punch.", Compander,
            () => Fx.Compander.On, on => SetFx(x => x with { Compander = x.Compander with { On = on } }, true),
            () => CompanderDelayMs is { } ms ? $"{ms} ms" : "Adds delay", () => Live.Trouble(FxId.Compander)),
        new("tube", "Vacuum tube", "Soft, even harmonics.", f =>
                f.Slider("Drive", TubeConfig.Min, TubeConfig.Max, 0.5, Fx.Tube.DriveDb, v => Fmt.Db1((float)v), v => SetFx(x => x with { Tube = x.Tube with { DriveDb = (float)v } })),
            () => Fx.Tube.On, on => SetFx(x => x with { Tube = x.Tube with { On = on } }, true), () => Fmt.Db1(Fx.Tube.DriveDb),
            () => Live.Trouble(FxId.Tube)),
        new("limiter", "Limiter", "Stops boosted sound from clipping.", f =>
            {
                if (Live.SelectedPlays && Live.State is { LimiterReductionDb: < -0.05f or > 0.05f } s)
                    f.Note($"Holding back {Math.Abs(s.LimiterReductionDb):0.0} dB right now.");
            },
            () => T.Limiter, on => Flip(Toggle.Limiter, on), () => "On"),
        Toggled("dynbass", "Dynamic bass", "Lifts bass at low levels and backs off as it gets loud.", Toggle.Dynbass, () => Fmt.Db1(T.DynBass / 10f), f =>
        {
            f.Slider("Amount", 0, 10, 0.1, T.DynBass / 10.0, v => "Up to " + Fmt.Db1((float)v), v => Tone(t => t with { DynBass = J.Round((float)v * 10) }));
            if (Fx.VirtualBass.On && Fx.VirtualBass.Strength > 0) f.Note("Virtual bass is also on; the two add up.", "ToneTextSecondaryBrush");
        }),
        Toggled("warmth", "Analog warmth", "Fuller low mids, softer top.", Toggle.Warmth, () => $"{T.Warmth}%", f =>
            f.Slider("Warmth", 0, 100, 1, T.Warmth, v => $"{v:0}%", v => Tone(t => t with { Warmth = (int)v }))),
        new("safety", "Ear safety", "Watches your listening level over the week. Every number is an estimate.", EarSafety,
            () => Fx.EarSafety.On, on => SetFx(x => x with { EarSafety = x.EarSafety with { On = on } }, true),
            () => $"{Live.Repo.Dose.WeekPercent:0}% this week", () => Live.Trouble(FxId.EarSafety)),
        new("scripts", "Scripts", "Up to three, run from top to bottom.", Scripts,
            () => Fx.LiveProg.ScriptsOn, on => SetFx(x => x with { LiveProg = x.LiveProg.Stack.Count == 0 ? x.LiveProg : x.LiveProg.Scripts(on) }, true),
            () => $"{Fx.LiveProg.Active.Count} of {Fx.LiveProg.Stack.Count}",
            () => Fx.LiveProg.Stack.Select(r => Live.ScriptTrouble(r.Id)).FirstOrDefault(x => x != null)),
    ];

    // Rows of a list look like small cards: the list paints nothing, the card shows hover and selection over all of it.

    private static void QuietList(ListViewBase list)
    {
        foreach (var state in new[] { "BackgroundPointerOver", "BackgroundPressed", "BackgroundSelected", "BackgroundSelectedPointerOver", "BackgroundSelectedPressed",
                     "SelectionIndicatorBrush", "SelectionIndicatorPointerOverBrush", "SelectionIndicatorPressedBrush" })
        {
            list.Resources["ListViewItem" + state] = ToneBrushes.Get("ToneTransparentBrush");
        }
    }

    private static Border ListCard(UIElement content, Func<bool> chosen)
    {
        var card = new Border { Child = content, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 6, 8, 6) };
        var over = false;
        void Paint()
        {
            card.Background = ToneBrushes.Get(chosen() ? "ToneSelectedBrush" : over ? "ToneHoverBrush" : "ToneCardBrush");
            card.BorderBrush = ToneBrushes.Get(chosen() ? "ToneSelectedBorderBrush" : "ToneCardBorderBrush");
        }
        card.PointerEntered += (_, _) => { over = true; Paint(); };
        card.PointerExited += (_, _) => { over = false; Paint(); };
        card.Loaded += (_, _) => Paint();
        Paint();
        return card;
    }

    private static ListViewItem ListRow(Border card, object tag, string name)
    {
        var row = new ListViewItem
        {
            Content = card, Tag = tag, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0, 0, 0, 6), MinHeight = 0,
        };
        AutomationProperties.SetName(row, name);
        return row;
    }

    // Parametric EQ

    private static void SetParametric(bool on) => SetFx(x => x with { Parametric = x.Parametric with { On = on } }, true);

    private static void EqPresetChoice(Form f)
    {
        var cfg = Fx.Parametric;
        var names = new[] { EqPresets.OwnName }.Concat(EqPresets.All.Select(p => p.Name)).ToList();
        var at = EqPresets.All.ToList().FindIndex(p => p.Id == cfg.Preset) + 1;
        names[at] = EqPresets.NameOf(cfg);
        f.Combo("Preset", names, at, k =>
        {
            if (k == at)
            {
                return;
            }
            var before = Fx.Parametric;
            var preset = k == 0 ? null : EqPresets.All[k - 1];
            Live.Band = 0;
            SetFx(x => x with { Parametric = EqPresets.Apply(x.Parametric, preset) }, true);
            App.Main?.Notice($"{preset?.Name ?? EqPresets.OwnName} applied", () => SetFx(x => x with { Parametric = before }, true));
        });
    }

    /// <summary>The bands take over the curve, which then has to be flat or it would count twice.</summary>
    private static void FromCurve()
    {
        Live.Band = 0;
        Live.Edit(p => p with
        {
            Tone = p.Tone with { Shape = EqShape.Flat, Gains = EqMath.ShapeGains(EqShape.Flat, 0) },
            Fx = p.Fx with { Parametric = new ParametricConfig(true, Core.Parametric.FromGraphic(p.Tone.Gains)) },
        });
    }

    private static void Bands(Func<List<PeqBand>, List<PeqBand>> f, bool rebuild = true) =>
        SetFx(x => x with { Parametric = x.Parametric with { Bands = f(x.Parametric.Bands.ToList()).ToEqList() } }, rebuild);

    private static void Band(int i, Func<PeqBand, PeqBand> f, bool rebuild = false) => Bands(l =>
    {
        if (i < l.Count) l[i] = f(l[i]).Clamped();
        return l;
    }, rebuild);

    /// <summary>Three significant figures.</summary>
    private static float Tidy(float f)
    {
        var step = f < 100 ? 1f : f < 1000 ? 5f : f < 10000 ? 50f : 500f;
        return J.Round(f / step) * step;
    }

    private static void Parametric(Form f)
    {
        var bands = Fx.Parametric.Bands;
        Live.Band = Math.Clamp(Live.Band, 0, Math.Max(0, bands.Count - 1));
        var i = Live.Band;
        EqPresetChoice(f);
        var list = new ListView { MaxHeight = 190, SelectionMode = ListViewSelectionMode.Single };
        AutomationProperties.SetName(list, "Bands");
        QuietList(list);
        for (var k = 0; k < bands.Count; k++)
        {
            var b = bands[k];
            var index = k;
            var on = new ToneToggle { IsOn = b.On };
            AutomationProperties.SetName(on, $"Band {k + 1}");
            on.Toggled += (_, _) => Band(index, x => x with { On = on.IsOn });
            var card = ListCard(Form.Split(Form.Lines($"Band {k + 1}", $"{b.Type.Label()} · {Fmt.Hz(b.Freq)}{(b.Type.UsesGain() ? " · " + Fmt.Db1(b.GainDb) : "")}"), on), () => index == Live.Band);
            list.Items.Add(ListRow(card, index, $"Band {k + 1}"));
        }
        list.SelectedIndex = bands.Count == 0 ? -1 : i;
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex != Live.Band)
            {
                Live.Band = list.SelectedIndex;
                Live.Edit(p => p);
            }
        };
        if (bands.Count > 0) f.Add(list);
        var buttons = new List<(string, Action)>();
        if (bands.Count < ParametricConfig.MaxBands)
            buttons.Add(("Add", () => { Live.Band = bands.Count; Bands(l => [.. l, new PeqBand()]); }));
        if (bands.Count > 0) buttons.Add(("Delete", () => { Live.Band = Math.Max(0, i - 1); Bands(l => { l.RemoveAt(i); return l; }); }));
        // a flat curve has nothing to give, and would take the bands away
        if (T.Gains.Any(g => g != 0)) buttons.Add(("From curve", FromCurve));
        f.Buttons([.. buttons]);
        if (bands.Count == 0) return;
        var band = bands[i];
        var types = Enum.GetValues<PeqType>();
        f.Combo("Type", types.Select(t => t.Label()).ToList(), (int)band.Type, k => Band(i, x => x with { Type = types[k] }, true));
        var span = Math.Log(PeqBand.FreqMax / PeqBand.FreqMin);
        f.Slider("Frequency", 0, 1, 0.001, Math.Log(band.Freq / PeqBand.FreqMin) / span, v => Fmt.Hz(Tidy(PeqBand.FreqMin * (float)Math.Exp(v * span))),
            v => Band(i, x => x with { Freq = Tidy(PeqBand.FreqMin * (float)Math.Exp(v * span)) }));
        if (band.Type.UsesGain())
            f.Slider("Gain", -PeqBand.GainMax, PeqBand.GainMax, 0.5, band.GainDb, v => Fmt.Db1((float)v), v => Band(i, x => x with { GainDb = (float)v }));
        var q = Math.Log(PeqBand.QMax / PeqBand.QMin);
        string QText(double v) => (PeqBand.QMin * Math.Exp(v * q)).ToString("0.00");
        f.Slider("Q", 0, 1, 0.005, Math.Log(band.Q / PeqBand.QMin) / q, QText, v => Band(i, x => x with { Q = (float)Math.Round(PeqBand.QMin * Math.Exp(v * q), 2) }));
        var channels = Enum.GetValues<PeqChannel>();
        f.Segment("Channel", channels.Select(c => c.Label()).ToList(), (int)band.Channel, k => Band(i, x => x with { Channel = channels[k] }, true));
    }

    // AutoEQ, DDC, hearing

    private static void AutoEq(Form f)
    {
        if (!Headphones)
        {
            f.Note("A profile applies while headphones are the output.");
            return;
        }
        var used = Live.AutoEq;
        if (used == null)
        {
            f.Buttons(("Choose profile", () => Pickers.AutoEq()));
            return;
        }
        f.Add(Form.Lines(used.Profile.Label, $"{used.Profile.Source} · preamp {Fmt.Db1(used.Profile.PreampDb)} · {used.Profile.Filters.Count} filters"));
        f.Buttons(("Change", () => Pickers.AutoEq()), ("Edit", () => Pickers.EditAutoEq()),
            ("Remove", () => Live.Store.SaveAutoEq(used.Key, used.DeviceName, null)));
    }

    private static void Ddc(Form f)
    {
        var used = Live.Ddc;
        if (used != null)
            f.Add(Form.Lines(used.Data.Name, $"{used.Data.Sections} sections · preamp {Fmt.Db1(used.Data.PreampDb)}"));
        var buttons = new List<(string, Action)> { ("Browse", () => Pickers.Ddc()), ("Import file", () => Pickers.ImportDdc()) };
        if (used != null) buttons.Add(("Remove", () => Live.Store.SaveDdc(used.Key, used.DeviceName, null)));
        f.Buttons([.. buttons]);
    }

    private static void Hearing(Form f)
    {
        if (!Headphones)
        {
            f.Note("The test needs headphones as the output.");
            return;
        }
        var result = Live.Repo.HearingFor(Live.Route.Key);
        if (result != null)
        {
            f.Slider("Strength", 0, 100, 1, Fx.Hearing.Strength, v => $"{v:0}%", v => SetFx(x => x with { Hearing = x.Hearing with { Strength = (int)v } }));
            for (var i = 0; i < Core.Hearing.Freqs.Length; i++)
                f.Add(Ui.Row(Fmt.Hz(Core.Hearing.Freqs[i]), Ui.Value($"L {Fmt.Db1(result.Left.ElementAtOrDefault(i))}   R {Fmt.Db1(result.Right.ElementAtOrDefault(i))}"), "ToneLabelText"));
            f.Buttons(("Retake", () => HearingTest.Show()), ("Forget", () => Live.Repo.SaveHearing(Live.Route.Key, null)));
        }
        else
        {
            f.Buttons(("Take the test", () => HearingTest.Show()));
            f.Note("Starts faint. Takes about two minutes in a quiet room.");
        }
    }

    // Space

    private static void Reverb(Form f)
    {
        f.Slider("Space amount", 0, 100, 1, S.Amount, v => $"{v:0}%", v => Space(s => s with { Amount = (int)v }));
        f.Segment("Kind", ["Adjustable", "Studio presets"], Fx.Reverb.UseEngine ? 1 : 0, i => SetFx(x => x with { Reverb = x.Reverb with { UseEngine = i == 1 } }, true));
        if (Fx.Reverb.UseEngine)
        {
            var list = EffectsConfig.EngineReverbs;
            f.Combo("Preset", list.Select(r => r.Name).ToList(), list.Select(r => r.Id).ToList().IndexOf(Fx.Reverb.Preset),
                i => SetFx(x => x with { Reverb = x.Reverb with { Preset = list[i].Id } }, true));
            return;
        }
        var rooms = Enum.GetValues<RoomPreset>();
        f.Combo("Room", rooms.Select(r => r.Label()).ToList(), (int)S.Room, i => Space(s => s.Custom() with { Room = rooms[i], Controls = rooms[i].Controls() }, true));
        void Control(string label, float value, Func<ReverbControls, float, ReverbControls> with, Func<float, string> text) =>
            f.Slider(label, 0, 100, 1, value * 100, v => text((float)v / 100), v => Space(s => s.Custom() with { Controls = with(s.Controls, (float)v / 100) }));
        Control("Size", S.Controls.Size, (c, v) => c with { Size = v }, ReverbMath.SizeLabel);
        Control("Decay", S.Controls.Decay, (c, v) => c with { Decay = v }, v => Fmt.Sec(ReverbMath.EffectiveDecayMs(S.Controls with { Decay = v })));
        Control("Wet", S.Controls.Wet, (c, v) => c with { Wet = v }, v => Fmt.Db(ReverbMath.WetDb(v)));
        Control("Pre-delay", S.Controls.PreDelay, (c, v) => c with { PreDelay = v }, v => $"{J.Round(v * ReverbMath.PreDelayMaxMs())} ms");
        Control("Damping", S.Controls.Damping, (c, v) => c with { Damping = v }, Fmt.Pct);
        Control("Density", S.Controls.Density, (c, v) => c with { Density = v }, Fmt.Pct);
    }

    private static void Convolver(Form f)
    {
        var ids = Live.Impulses.List();
        var labels = ids.Select(Convolvers.Label).ToList();
        f.Combo("Impulse response", labels, ids.IndexOf(Cap.ConvolverFile), i => SetCapture(c => c with { ConvolverFile = ids[i] }, true));
        if (Cap.ConvolverFile.Length > 0 && Convolvers.Blurb(Cap.ConvolverFile) is { } blurb) f.Note(blurb);
        var buttons = new List<(string, Action)> { ("Import file", () => Pickers.ImportImpulse()) };
        if (Cap.ConvolverFile.StartsWith("user:", StringComparison.Ordinal))
            buttons.Add(("Delete file", () => { Live.Impulses.Delete(Cap.ConvolverFile); SetCapture(c => c with { ConvolverFile = "" }, true); }));
        f.Buttons([.. buttons]);
        var modes = Enum.GetValues<IrMode>();
        f.Combo("Length", modes.Select(m => m.Label()).ToList(), (int)Fx.Convolver.Mode, i => SetFx(x => x with { Convolver = x.Convolver with { Mode = modes[i] } }, true));
        f.Switch("Normalise level", Fx.Convolver.Normalise, on => SetFx(x => x with { Convolver = x.Convolver with { Normalise = on } }, true));
    }

    // Dynamics

    private static readonly string[] Granularity = ["Very low", "Low", "Medium", "High", "Extreme"];
    private static readonly string[] Transforms = ["Uniform", "Wavelet", "Undersampling", "Time domain"];

    private static void Compander(Form f)
    {
        var c = Fx.Compander;
        void Set(Func<CompanderConfig, CompanderConfig> g, bool rebuild = false) => SetFx(x => x with { Compander = g(x.Compander) }, rebuild);
        f.Note($"Adds {(CompanderDelayMs is { } ms ? $"about {ms} ms of " : "")}delay. Turn it off for games and video calls.", "ToneTextSecondaryBrush");
        for (var i = 0; i < c.Freqs.Count && i < c.Gains.Count; i++)
        {
            var band = i;
            f.Slider(Fmt.Hz(c.Freqs[i]), -CompanderConfig.GainMax, CompanderConfig.GainMax, 0.1, c.Gains[i], v => v.ToString("+0.0;-0.0;0"),
                v => Set(k =>
                {
                    var g = k.Gains.ToList();
                    g[band] = (float)Math.Round(v, 1);
                    return k with { Gains = g.ToEqList() };
                }));
        }
        f.Slider("Time constant", CompanderConfig.TcMin, CompanderConfig.TcMax, 0.01, c.TimeConstant, v => $"{v:0.00} s", v => Set(k => k with { TimeConstant = (float)Math.Round(v, 2) }));
        f.Combo("Detail", Granularity, c.Granularity, i => Set(k => k with { Granularity = i }, true));
        f.Combo("Transform", Transforms, c.Resolution, i => Set(k => k with { Resolution = i }, true));
        if (c.Gains.Any(g => g != 0)) f.Buttons(("Zero all bands", () => Set(k => k with { Gains = new float[CompanderConfig.BandCount].ToEqList() }, true)));
        if (Sw.CompOn && (T.Dynamics > 0 || T.Night)) f.Note("The Compressor is also on; together they can sound flat.", "ToneTextSecondaryBrush");
    }

    private static void EarSafety(Form f)
    {
        var c = Fx.EarSafety;
        var dose = Live.Repo.Dose;
        void Set(Func<EarSafetyConfig, EarSafetyConfig> g, bool rebuild = false) => SetFx(x => x with { EarSafety = g(x.EarSafety) }, rebuild);
        f.Add(Form.Lines(dose.EstimatedDba > 0 ? $"About {dose.EstimatedDba:0} dBA now" : "No level yet",
            $"This week {dose.WeekPercent:0}% · today {dose.TodayPercent:0}%, {dose.TodayMinutes} min"));
        f.Add(new ProgressBar
        {
            Maximum = 100,
            Value = Math.Min(100, dose.WeekPercent),
            Foreground = ToneBrushes.Get(dose.WeekPercent >= 80 ? "ToneWarningBrush" : "ToneTextBrush"),
        });
        if (Math.Abs(dose.ReductionDb) > .1f) f.Note($"Turned down by {Math.Abs(dose.ReductionDb):0.0} dB.");
        var modes = Enum.GetValues<SafetyMode>();
        f.Segment("Mode", modes.Select(m => m.Label()).ToList(), (int)c.Mode, i => Set(k => k with { Mode = modes[i] }, true));
        if (c.Mode == SafetyMode.AutoGuard)
            f.Slider("Ceiling", EarSafetyConfig.CeilMin, EarSafetyConfig.CeilMax, 1, c.CeilingDba, v => $"{v:0} dBA", v => Set(k => k with { CeilingDba = (int)v }));
        f.Switch("Spike guard", c.SpikeGuard, on => Set(k => k with { SpikeGuard = on }));
        f.Switch("Skip speakers", c.SkipSpeaker, on => Set(k => k with { SkipSpeaker = on }));
        f.Slider("Headphones at full volume", EarSafetyConfig.SplMin, EarSafetyConfig.SplMax, 1, c.MaxSplDb, v => $"{v:0} dB", v => Set(k => k with { MaxSplDb = (int)v }));
        f.Buttons(("Reset the week", () => { Live.Repo.ResetDose(); Live.Edit(p => p); }));
    }

    // Scripts

    private static EqMap<string, float> Values(string id) => Fx.LiveProg.Values.GetValueOrDefault(id) ?? EqMap<string, float>.Empty;

    private static void ScriptParams(Form f, string id)
    {
        void Put(string key, float v) => SetFx(x => x with
        {
            LiveProg = x.LiveProg with { Values = x.LiveProg.Values.With(id, (x.LiveProg.Values.GetValueOrDefault(id) ?? EqMap<string, float>.Empty).With(key, v)) },
        });
        foreach (var q in Live.Repo.Params(id, Values(id)))
        {
            if (q.Options.Count > 0)
                f.Combo(q.Label, q.Options.Select(o => o.Trim()).ToList(), J.Round(q.Value), k => Put(q.Key, k));
            else if (q.Max > q.Min)
                f.Slider(q.Label, q.Min, q.Max, q.Step > 0 ? q.Step : (q.Max - q.Min) / 100, q.Value,
                    v => Shown(q, v), v => Put(q.Key, q.Clamp((float)v)));
        }
        if (Values(id).Count > 0)
            f.Buttons(("Reset parameters", () => SetFx(x => x with
            {
                LiveProg = x.LiveProg with { Values = new EqMap<string, EqMap<string, float>>(x.LiveProg.Values.Where(p => p.Key != id)) },
            }, true)));
    }

    private static string Shown(EelParam p, double v) =>
        p.Max - p.Min >= 100 && Math.Abs(v - Math.Round(v)) < 1e-4 ? $"{v:0}" : p.Format((float)v);

    /// <summary>The script whose parameters are open.</summary>
    private static string s_open = "";
    /// <summary>A script moved with the keyboard, whose row takes the focus again once the list is rebuilt.</summary>
    private static string? s_focus;

    private static void Scripts(Form f)
    {
        var l = Fx.LiveProg;
        var all = Live.Repo.Scripts();
        string Name(string id) => all.FirstOrDefault(x => x.Id == id)?.Name ?? PipelineStages.ScriptName(id);
        void Change(Func<LiveProgConfig, LiveProgConfig> g) => SetFx(x => x with { LiveProg = g(x.LiveProg) }, true);
        if (l.Stack.All(x => x.Id != s_open)) s_open = l.Stack.FirstOrDefault()?.Id ?? "";

        // the chosen script looks like a chosen card, without the list's own marks
        var list = new ListView { CanReorderItems = true, CanDragItems = true, AllowDrop = true, SelectionMode = ListViewSelectionMode.Single };
        AutomationProperties.SetName(list, "Scripts, in the order they run. Alt and the arrow keys move one.");
        QuietList(list);
        foreach (var r in l.Stack)
        {
            var on = new ToneToggle { IsOn = r.On };
            AutomationProperties.SetName(on, Name(r.Id));
            on.Toggled += (_, _) => Change(c => c.Enable(r.Id, on.IsOn));
            var remove = Ui.IconButton("\uE711", "Remove " + Name(r.Id), 12);
            remove.Click += (_, _) => Change(c => c.Remove(r.Id));
            var card = ListCard(Form.Split(Form.Lines(Name(r.Id), Live.ScriptTrouble(r.Id)), on, remove), () => r.Id == s_open);
            var row = ListRow(card, r.Id, Name(r.Id));
            if (r.Id == s_focus)
            {
                s_focus = null;
                row.Loaded += (_, _) => row.Focus(FocusState.Keyboard);
            }
            list.Items.Add(row);
        }
        list.SelectedIndex = l.Stack.Select(x => x.Id).ToList().IndexOf(s_open);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is ListViewItem { Tag: string id } && id != s_open)
            {
                s_open = id;
                Live.Edit(p => p);
            }
        };
        list.DragItemsCompleted += (_, _) =>
        {
            var order = list.Items.OfType<ListViewItem>().Select(i => (string)i.Tag).ToList();
            Change(c => c with { Stack = order.Select(id => c.Stack.First(x => x.Id == id)).ToEqList() });
        };
        list.PreviewKeyDown += (_, e) =>
        {
            var alt = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            var by = e.Key == Windows.System.VirtualKey.Up ? -1 : e.Key == Windows.System.VirtualKey.Down ? 1 : 0;
            if (alt && by != 0 && s_open.Length > 0)
            {
                e.Handled = true;
                s_focus = s_open;
                Change(c => c.Move(s_open, by));
            }
        };
        if (l.Stack.Count > 0) f.Add(list);
        var add = Ui.Secondary("Add script", (_, _) => Pickers.Scripts(id => s_open = id));
        add.IsEnabled = !l.Full;
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        f.Add(add);
        if (l.Full) f.Note("Three scripts at most. Remove one to add another.");
        if (s_open.Length == 0) return;
        f.Divider();
        f.Add(Ui.Title(Name(s_open)));
        if (all.FirstOrDefault(x => x.Id == s_open)?.Blurb is { Length: > 0 } blurb) f.Note(blurb);
        ScriptParams(f, s_open);
    }
}
