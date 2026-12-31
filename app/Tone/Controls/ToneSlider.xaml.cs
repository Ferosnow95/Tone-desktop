using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Tone.Controls;

/// <summary>
/// Slider restyled with the Tone palette. The properties go straight to the inner slider, and
/// <see cref="ValueChanged"/> fires for the user's changes only, never for values set from code.
/// </summary>
public sealed partial class ToneSlider : UserControl
{
    private bool _setting;

    public ToneSlider()
    {
        InitializeComponent();
        Inner.ValueChanged += (_, e) =>
        {
            if (!_setting)
            {
                ValueChanged?.Invoke(this, e);
            }
        };
    }

    public event RangeBaseValueChangedEventHandler? ValueChanged;

    /// <summary>The slider inside, for its automation name.</summary>
    public Slider Slider => Inner;

    private void Set(Action a)
    {
        _setting = true;
        a();
        _setting = false;
    }

    public Orientation Orientation
    {
        get => Inner.Orientation;
        set => Inner.Orientation = value;
    }

    public double Minimum
    {
        get => Inner.Minimum;
        set => Set(() => Inner.Minimum = value);
    }

    public double Maximum
    {
        get => Inner.Maximum;
        set => Set(() => Inner.Maximum = value);
    }

    public double StepFrequency
    {
        get => Inner.StepFrequency;
        set => Set(() => Inner.StepFrequency = Inner.SmallChange = value);
    }

    public double Value
    {
        get => Inner.Value;
        set => Set(() => Inner.Value = value);
    }
}
