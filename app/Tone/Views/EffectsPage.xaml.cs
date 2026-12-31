using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Tone.Controls;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Services;

namespace Tone.Views;

/// <summary>
/// Effect chain of the output selected in the Outputs column. Each output either links to the global
/// chain or has its own. Edits to the playing output's chain are heard immediately; edits to another
/// output's chain apply when it starts playing.
/// </summary>
public sealed partial class EffectsPage : Page, IEngineAware
{
    private static readonly string[] EffectNames = ["Fidelity", "Ambience", "Surround", "Dynamic Boost", "Bass"];
    private const double GraphW = 268;
    private const double GraphH = 130;

    private readonly SegmentedControl _scope = new() { Segments = "Custom,Link to Global" };
    private readonly Button _copy;
    private readonly ToneSlider _depth = new() { Minimum = 0, Maximum = 200, StepFrequency = 5, Width = 140 };
    private readonly TextBlock _depthValue = Ui.Value("100%");
    private readonly ToneSlider _preamp = new() { Minimum = -20, Maximum = 0, StepFrequency = 0.5 };
    private readonly TextBlock _preampValue = Ui.Value("0.0 dB");
    private readonly StackPanel _autoEqPick = new() { Spacing = 10 };
    private readonly StackPanel _autoEqChosen = new() { Spacing = 10 };
    private readonly (ToneToggle Toggle, ToneSlider Slider, TextBlock Value)[] _fx = new (ToneToggle, ToneSlider, TextBlock)[5];
    private readonly SegmentedControl _curve = new() { Segments = string.Join(",", Eq.Curves) };
    private readonly ComboBox _bands = Ui.Select(Eq.BandCounts.Select(b => b.ToString()), 1, 76);
    private readonly Grid _eqGrid = new() { ColumnSpacing = 4, MinHeight = 220 };
    private readonly List<ToneSlider> _eqSliders = [];
    private readonly TextBlock _note = Ui.Label("");
    private Polyline _response = null!;
    private Polyline _target = null!;
    private readonly ToneToggle _autoEqOn = new();
    private readonly AutoSuggestBox _autoEqSearch = new() { PlaceholderText = "Search headphones", QueryIcon = new SymbolIcon(Symbol.Find) };
    private readonly TextBlock _autoEqName = Ui.Value("None");
    private readonly ToneSlider _balance = new() { Minimum = -12, Maximum = 12, StepFrequency = 0.5 };
    private readonly TextBlock _balanceValue = Ui.Value("C");
    private bool _updating;
    private float[] _freqs = [];

    // Tone's own effects after the FxSound chain. The compressor is kept in the settings but not offered.
    private static readonly string[] PostNames = ["Reverb", "Crossfeed", "Stereo widening", "Compressor", "Limiter"];
    private static readonly int[] PostShown = [0, 1, 2, 4];
    // The sound engine's reverb presets, in the order the engine wrapper expects (post.cpp).
    private static readonly string[] Rooms =
        ["Modern room", "Modern hall", "Default", "Small hall 1", "Small hall 2", "Medium hall", "Large hall", "Small room 1", "Small room 2", "Medium room", "Large room"];
    private static readonly (string Name, float Min, float Max, float Step, string Unit)[][] PostParamInfo =
    [
        [("Room", 0, 10, 1, "room")],
        [("Amount", 0, 1, 0.01f, "%")],
        [("Width", 0, 1, 0.01f, "%")],
        [("Threshold", -40, 0, 0.5f, "dB"), ("Ratio", 1, 10, 0.1f, ":1"), ("Attack", 1, 100, 1, "ms"), ("Release", 20, 1000, 10, "ms"), ("Makeup", 0, 12, 0.5f, "dB")],
        [("Release", 10, 500, 5, "ms")],
    ];
    private readonly (ToneToggle Toggle, ToneSlider Slider, TextBlock Value)[] _post = new (ToneToggle, ToneSlider, TextBlock)[5];
    private readonly ComboBox _postPick = Ui.Select([.. PostShown.Select(i => PostNames[i])], 0, 268);
    private int PickedPost => PostShown[Math.Max(0, _postPick.SelectedIndex)];
    private readonly StackPanel _postParams = new() { Spacing = 8 };

    public EffectsPage()
    {
        InitializeComponent();
        _copy = Ui.Secondary("Copy to…");
        Build();
        Loaded += (_, _) =>
        {
            OutputState.SelectionChanged += Refresh;
            OutputState.DevicesChanged += Refresh;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            OutputState.SelectionChanged -= Refresh;
            OutputState.DevicesChanged -= Refresh;
        };
    }

    private string? Id => OutputState.SelectedId;

    /// <summary>The chain being edited: the output's own, or the global one when linked.</summary>
    private OutputProfile Editing => OutputState.EffectiveProfile(Id);

    private void Edited()
    {
        OutputState.ProfileEdited(Id);
        RefreshDerived();
    }

    private void Build()
    {
        _scope.SelectionChanged += (_, _) =>
        {
            if (_updating || Id == null)
            {
                return;
            }
            var stored = OutputState.StoredProfile(Id);
            bool link = _scope.SelectedIndex == 1;
            if (!link && stored.LinkGlobal)
            {
                // Start the custom chain from the global one.
                var copy = Settings.Current.Global.Clone();
                copy.LinkGlobal = false;
                Settings.Current.Outputs[Id] = copy;
            }
            else
            {
                stored.LinkGlobal = link;
            }
            Edited();
            Refresh();
        };
        _copy.Flyout = new MenuFlyout();
        ((MenuFlyout)_copy.Flyout).Opening += (_, _) => BuildCopyMenu();
        Shell.HeaderControls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _scope, _copy } };

        // Effects grid.
        // The engine does not process these, so the cards stay hidden.
        var grid = new Grid { ColumnSpacing = 12, Visibility = Visibility.Collapsed };
        for (int i = 0; i < EffectNames.Length; i++)
        {
            int index = i;
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var toggle = new ToneToggle();
            var slider = new ToneSlider { Minimum = 0, Maximum = 10, StepFrequency = 0.1 };
            var value = Ui.Value("0.0");
            value.HorizontalAlignment = HorizontalAlignment.Right;
            var name = new TextBlock { Text = EffectNames[i], FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = ToneBrushes.Get("ToneTextBrush") };
            var top = new Grid { ColumnSpacing = 6 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.Children.Add(name);
            Grid.SetColumn(toggle, 1);
            top.Children.Add(toggle);
            var card = Ui.Card(new StackPanel { Spacing = 12, Children = { top, slider, value } }, 14);
            Grid.SetColumn(card, i);
            grid.Children.Add(card);
            _fx[i] = (toggle, slider, value);

            toggle.Toggled += (_, _) =>
            {
                if (_updating)
                {
                    return;
                }
                var p = Editing;
                p.EffectOn[index] = toggle.IsOn;
                if (toggle.IsOn && p.Effects[index] <= 0)
                {
                    p.Effects[index] = 5;
                }
                Edited();
                RefreshControls();
            };
            slider.ValueChanged += (_, e) =>
            {
                if (_updating)
                {
                    return;
                }
                var p = Editing;
                p.Effects[index] = (float)e.NewValue;
                p.EffectOn[index] = e.NewValue > 0;
                value.Text = e.NewValue.ToString("0.0");
                Edited();
                _updating = true;
                toggle.IsOn = p.EffectOn[index];
                _updating = false;
            };
        }

        var postGrid = new Grid { ColumnSpacing = 12 };
        for (int i = 0; i < PostNames.Length; i++)
        {
            int index = i;
            if (PostShown.Contains(i))
            {
                postGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            var toggle = new ToneToggle();
            var info = PostParamInfo[i][0];
            var slider = new ToneSlider { Minimum = index == 4 ? -6 : info.Min, Maximum = index == 4 ? 0 : info.Max, StepFrequency = index == 4 ? 0.1 : info.Step };
            var value = Ui.Value("");
            value.HorizontalAlignment = HorizontalAlignment.Right;
            var name = new TextBlock { Text = PostNames[i], FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = ToneBrushes.Get("ToneTextBrush") };
            var top = new Grid { ColumnSpacing = 6 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.Children.Add(name);
            Grid.SetColumn(toggle, 1);
            top.Children.Add(toggle);
            var card = Ui.Card(new StackPanel { Spacing = 12, Children = { top, slider, value } }, 14);
            card.Tapped += (_, _) => _postPick.SelectedIndex = Array.IndexOf(PostShown, index);
            if (PostShown.Contains(index))
            {
                Grid.SetColumn(card, postGrid.Children.Count);
                postGrid.Children.Add(card);
            }
            _post[i] = (toggle, slider, value);
            toggle.Toggled += (_, _) =>
            {
                if (_updating)
                {
                    return;
                }
                Editing.PostOn[index] = toggle.IsOn;
                Edited();
                RefreshControls();
            };
            slider.ValueChanged += (_, e) =>
            {
                if (_updating)
                {
                    return;
                }
                if (index == 4)
                {
                    // The limiter's main control is the ceiling, shared with Monitor.
                    Settings.Current.LimiterCeiling = (float)e.NewValue;
                }
                else
                {
                    Editing.PostParams[index][0] = (float)e.NewValue;
                }
                value.Text = FormatPost(index, 0, (float)e.NewValue);
                Edited();
            };
        }
        _postPick.SelectionChanged += (_, _) => BuildPostParams();

        // Equalizer.
        _curve.SelectionChanged += (_, _) =>
        {
            if (_updating)
            {
                return;
            }
            var p = Editing;
            p.Curve = Eq.Curves[_curve.SelectedIndex];
            if (p.Curve != "Custom")
            {
                p.EqGains = Eq.CurveGains(p.Curve, _freqs);
            }
            p.Preset = null;
            Edited();
            RefreshControls();
        };
        _bands.SelectionChanged += (_, _) =>
        {
            if (_updating || _bands.SelectedIndex < 0)
            {
                return;
            }
            var p = Editing;
            p.BandCount = Eq.BandCounts[_bands.SelectedIndex];
            p.EqGains = new float[p.BandCount];
            _freqs = Eq.FrequenciesFor(p.BandCount);
            p.EqGains = Eq.CurveGains(p.Curve == "Custom" ? "Flat" : p.Curve, _freqs);
            Edited();
            BuildEqSliders();
            RefreshControls();
        };
        _depth.ValueChanged += (_, e) =>
        {
            if (_updating)
            {
                return;
            }
            Editing.EqDepth = (float)(e.NewValue / 100.0);
            _depthValue.Text = $"{e.NewValue:0}%";
            Edited();
        };
        var depthLabel = Ui.Label("Depth");
        depthLabel.VerticalAlignment = VerticalAlignment.Center;
        _depth.VerticalAlignment = VerticalAlignment.Center;
        _depthValue.VerticalAlignment = VerticalAlignment.Center;
        _depthValue.Width = 44;
        var eqHeader = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { depthLabel, _depth, _depthValue, _curve, _bands } };
        var eq = Ui.TitledCard("Equalizer", _eqGrid, eqHeader);


        Shell.MainContent = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Spacing = 16, Padding = new Thickness(0, 0, 12, 0), Children = { _note, Ui.Label("Effects"), grid, postGrid, eq } },
        };

        // Details: chain response first (pinned), then AutoEQ and balance.
        var graph = Ui.Graph(GraphW, GraphH, out _response, out _target);
        var graphCard = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderBrush = ToneBrushes.Get("ToneCardBorderBrush"),
            BorderThickness = new Thickness(1),
            Child = graph,
        };
        var legend = new Grid();
        legend.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        legend.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var chainLegend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new Rectangle { Width = 12, Height = 2, Fill = ToneBrushes.Get("ToneAccentBrush"), VerticalAlignment = VerticalAlignment.Center }, Ui.Label("Chain") } };
        var harman = Ui.Label("- - Harman");
        Grid.SetColumn(harman, 1);
        legend.Children.Add(chainLegend);
        legend.Children.Add(harman);

        _autoEqSearch.TextChanged += async (s, e) =>
        {
            if (e.Reason != AutoSuggestionBoxTextChangeReason.UserInput || s.Text.Length < 2)
            {
                return;
            }
            string q = s.Text;
            var index = await AutoEq.GetIndexAsync();
            if (q != s.Text)
            {
                return;
            }
            s.ItemsSource = index.Where(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Select(x => x.Name).Take(12).ToList();
        };
        _autoEqSearch.QuerySubmitted += async (s, e) =>
        {
            string? name = e.ChosenSuggestion as string ?? (s.ItemsSource as List<string>)?.FirstOrDefault();
            if (name == null)
            {
                return;
            }
            s.Text = "";
            _autoEqName.Text = "Loading…";
            var correction = await AutoEq.GetCorrectionAsync(name);
            var p = Editing;
            if (correction == null)
            {
                _autoEqName.Text = "Could not load " + name;
                return;
            }
            p.AutoEqName = name;
            p.AutoEqCorrection = correction;
            p.AutoEqPreamp = Eq.SuggestedPreamp(correction);
            p.AutoEqOn = true;
            Edited();
            RefreshControls();
        };
        _autoEqOn.Toggled += (_, _) =>
        {
            if (_updating)
            {
                return;
            }
            var p = Editing;
            p.AutoEqOn = _autoEqOn.IsOn && p.AutoEqCorrection != null;
            Edited();
            RefreshControls();
        };
        _preamp.ValueChanged += (_, e) =>
        {
            if (_updating)
            {
                return;
            }
            Editing.AutoEqPreamp = (float)e.NewValue;
            _preampValue.Text = $"{e.NewValue:0.0} dB";
            Edited();
        };
        var hint = Ui.Label("Pick your headphones to load a correction.");
        hint.TextWrapping = TextWrapping.Wrap;
        _autoEqPick.Children.Add(_autoEqSearch);
        _autoEqPick.Children.Add(hint);
        var chip = new Grid { ColumnSpacing = 10 };
        chip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        chip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _autoEqName.TextWrapping = TextWrapping.Wrap;
        chip.Children.Add(_autoEqName);
        Grid.SetColumn(_autoEqOn, 1);
        chip.Children.Add(_autoEqOn);
        _autoEqChosen.Children.Add(Ui.Card(chip, 12));
        _autoEqChosen.Children.Add(Ui.SliderRow("Preamp", _preamp, _preampValue, 60));
        _autoEqChosen.Children.Add(Ui.Secondary("Change headphones", (_, _) =>
        {
            var p = Editing;
            p.AutoEqName = null;
            p.AutoEqCorrection = null;
            p.AutoEqOn = false;
            Edited();
            RefreshControls();
        }));

        _balance.ValueChanged += (_, e) =>
        {
            if (_updating)
            {
                return;
            }
            Editing.Balance = (float)e.NewValue;
            _balanceValue.Text = FormatBalance(e.NewValue);
            Edited();
        };

        Shell.DetailsContent = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Spacing = 18,
                Padding = new Thickness(6, 18, 4, 4),
                Children =
                {
                    Ui.Section("Chain response", graphCard, legend),
                    Ui.Divider(),
                    Ui.Section("AutoEQ", _autoEqPick, _autoEqChosen),
                    Ui.Divider(),
                    Ui.Section("Balance", Ui.SliderRow("Balance", _balance, _balanceValue)),
                    Ui.Divider(),
                    Ui.Section("Effect settings", _postPick, _postParams),
                },
            },
        };
        Ui.Plot(_target, Eq.HarmanTarget, GraphW, GraphH, 15);
    }

    private static string FormatPost(int effect, int param, float v)
    {
        if (effect == 4 && param == 0)
        {
            return $"{v:0.0} dB";
        }
        var info = PostParamInfo[effect][param];
        if (info.Unit == "room")
        {
            return Rooms[Math.Clamp((int)MathF.Round(v), 0, Rooms.Length - 1)];
        }
        return info.Unit == "%" ? $"{v * 100:0}%" : info.Unit == ":1" ? $"{v:0.0}:1" : $"{v:0.#} {info.Unit}";
    }

    private void BuildPostParams()
    {
        _postParams.Children.Clear();
        int fx = PickedPost;
        var p = Editing;
        if (fx == 4)
        {
            _postParams.Children.Add(Ui.Label("Always last in the chain. Ceiling is set here or on Monitor."));
        }
        var infos = PostParamInfo[fx];
        for (int i = 0; i < infos.Length; i++)
        {
            int param = fx == 4 ? 1 : i;
            var info = infos[i];
            var slider = new ToneSlider { Minimum = info.Min, Maximum = info.Max, StepFrequency = info.Step };
            float current = param < p.PostParams[fx].Length ? p.PostParams[fx][param] : info.Min;
            slider.Value = current;
            var value = Ui.Value(FormatPost(fx, i, current));
            if (fx == 4)
            {
                value.Text = $"{current:0} ms";
            }
            slider.ValueChanged += (_, e) =>
            {
                var prof = Editing;
                if (param < prof.PostParams[fx].Length)
                {
                    prof.PostParams[fx][param] = (float)e.NewValue;
                }
                value.Text = fx == 4 ? $"{e.NewValue:0} ms" : FormatPost(fx, param, (float)e.NewValue);
                Edited();
                if (param == 0 && fx != 4)
                {
                    _updating = true;
                    _post[fx].Slider.Value = e.NewValue;
                    _post[fx].Value.Text = FormatPost(fx, 0, (float)e.NewValue);
                    _updating = false;
                }
            };
            _postParams.Children.Add(Ui.SliderRow(info.Name, slider, value, 72));
        }
    }

    private static string FormatBalance(double db) =>
        Math.Abs(db) < 0.25 ? "C" : db < 0 ? $"L {-db:0.#}" : $"R {db:0.#}";

    private void BuildCopyMenu()
    {
        var menu = (MenuFlyout)_copy.Flyout;
        menu.Items.Clear();
        var source = Editing;
        foreach (var o in OutputState.Outputs.Where(o => o.Id != Id))
        {
            var item = new MenuFlyoutItem { Text = OutputState.ShortName(o) };
            string target = o.Id;
            item.Click += (_, _) =>
            {
                var copy = source.Clone();
                copy.LinkGlobal = false;
                Settings.Current.Outputs[target] = copy;
                OutputState.ProfileEdited(target);
            };
            menu.Items.Add(item);
        }
        var global = new MenuFlyoutItem { Text = "Global chain" };
        global.Click += (_, _) =>
        {
            var copy = source.Clone();
            copy.LinkGlobal = false;
            Settings.Current.Global = copy;
            OutputState.ProfileEdited(null);
        };
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(global);
    }

    public void Refresh()
    {
        try
        {
            var d = OutputState.Selected;
            Shell.Qualifier = d != null ? OutputState.ShortName(d) : "Global";
            var p = Editing;
            _freqs = Eq.FrequenciesFor(p.BandCount);
            if (p.EqGains.Length != p.BandCount)
            {
                p.EqGains = new float[p.BandCount];
            }
            BuildEqSliders();
            RefreshControls();
        }
        catch (Exception ex)
        {
            Log.Error("Effects refresh", ex);
        }
    }

    private void BuildEqSliders()
    {
        _eqGrid.Children.Clear();
        _eqGrid.ColumnDefinitions.Clear();
        _eqSliders.Clear();
        var p = Editing;
        // The engine holds one band layout; when this chain has another band count, show its count anyway.
        int n = p.BandCount;
        for (int i = 0; i < n; i++)
        {
            int band = i;
            _eqGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var slider = new ToneSlider { Orientation = Orientation.Vertical, Minimum = Eq.MinGain, Maximum = Eq.MaxGain, StepFrequency = 0.5, Height = 180, HorizontalAlignment = HorizontalAlignment.Center };
            slider.ValueChanged += (_, e) =>
            {
                if (_updating)
                {
                    return;
                }
                var prof = Editing;
                if (band < prof.EqGains.Length)
                {
                    prof.EqGains[band] = (float)e.NewValue;
                }
                prof.Curve = "Custom";
                prof.Preset = null;
                _updating = true;
                _curve.SelectedIndex = Array.IndexOf(Eq.Curves, "Custom");
                _updating = false;
                Edited();
            };
            string label = band < _freqs.Length ? Eq.FormatFrequency(_freqs[band]) : "";
            var text = Ui.Label(label);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.FontSize = n > 20 ? 10 : 12;
            var col = new StackPanel { Spacing = 6, Children = { slider, text } };
            Grid.SetColumn(col, i);
            _eqGrid.Children.Add(col);
            _eqSliders.Add(slider);
        }
    }

    private void RefreshControls()
    {
        _updating = true;
        try
        {
            var stored = OutputState.StoredProfile(Id);
            var p = Editing;
            _scope.SelectedIndex = stored.LinkGlobal ? 1 : 0;
            for (int i = 0; i < _fx.Length; i++)
            {
                _fx[i].Toggle.IsOn = p.EffectOn[i];
                _fx[i].Slider.Value = p.EffectOn[i] ? p.Effects[i] : 0;
                _fx[i].Value.Text = (p.EffectOn[i] ? p.Effects[i] : 0).ToString("0.0");
            }
            _curve.SelectedIndex = Math.Max(0, Array.IndexOf(Eq.Curves, p.Curve));
            _bands.SelectedIndex = Math.Max(0, Array.IndexOf(Eq.BandCounts, p.BandCount));
            for (int i = 0; i < _eqSliders.Count && i < p.EqGains.Length; i++)
            {
                _eqSliders[i].Value = p.EqGains[i];
            }
            if (p.PostOn.Length < 5 || p.PostParams.Length < 5)
            {
                p.PostOn = [false, false, false, false, true];
                p.PostParams = OutputProfile.PostDefaults();
            }
            for (int i = 0; i < _post.Length; i++)
            {
                _post[i].Toggle.IsOn = p.PostOn[i];
                float v = i == 4 ? Settings.Current.LimiterCeiling : p.PostParams[i][0];
                _post[i].Slider.Value = v;
                _post[i].Value.Text = FormatPost(i, 0, v);
            }
            _autoEqOn.IsOn = p.AutoEqOn;
            _autoEqName.Text = p.AutoEqName ?? "";
            bool chosen = p.AutoEqName != null && p.AutoEqCorrection != null;
            _autoEqPick.Visibility = chosen ? Visibility.Collapsed : Visibility.Visible;
            _autoEqChosen.Visibility = chosen ? Visibility.Visible : Visibility.Collapsed;
            _preamp.Value = p.AutoEqPreamp;
            _preampValue.Text = $"{p.AutoEqPreamp:0.0} dB";
            _depth.Value = p.EqDepth * 100;
            _depthValue.Text = $"{p.EqDepth * 100:0}%";
            _balance.Value = p.Balance;
            _balanceValue.Text = FormatBalance(p.Balance);

            bool playing = OutputState.Selected is { IsOutput: true };
            _note.Text = stored.LinkGlobal
                ? "Linked to the global chain: changes here apply to every linked output."
                : playing ? "" : "This output isn't playing. Changes apply when it does.";
            _note.Visibility = string.IsNullOrEmpty(_note.Text) ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            _updating = false;
        }
        RefreshDerived();
        BuildPostParams();
    }

    private void RefreshDerived()
    {
        var p = Editing;
        Ui.Plot(_response, Eq.ChainResponse(p, _freqs), GraphW, GraphH, 15);
    }


}
