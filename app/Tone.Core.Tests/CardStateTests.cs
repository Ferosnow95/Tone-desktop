using Tone.Core;
using Xunit;

namespace Tone.Core.Tests;

public class CardStateTests
{
    private static Profile Zeroed() => new()
    {
        Tone = new ToneConfig { Bass = 0, Loudness = 0, DynBass = 0, Warmth = 0, Dynamics = 0 },
        Fx = new EffectsConfig { VirtualBass = new VirtualBassConfig() with { On = true, Strength = 0 } },
    };

    [Theory]
    [InlineData("comp")]
    [InlineData("dynbass")]
    [InlineData("warmth")]
    [InlineData("bass")]
    [InlineData("loudness")]
    [InlineData("vbass")]
    public void NothingToDoReadsOffAndSwitchingOnGivesAnAmount(string card)
    {
        var p = Zeroed();
        Assert.False(CardState.IsOn(card, p));
        Assert.True(CardState.IsOn(card, CardState.Set(card, p, true)));
        Assert.False(CardState.IsOn(card, CardState.Set(card, CardState.Set(card, p, true), false)));
    }

    [Fact]
    public void ModerateAmounts()
    {
        var p = Zeroed();
        foreach (var card in new[] { "comp", "dynbass", "warmth", "bass", "loudness", "vbass" }) p = CardState.Set(card, p, true);
        Assert.Equal((30, 50, 35, 40, 30, 25),
            (p.Tone.Dynamics, p.Tone.DynBass, p.Tone.Warmth, p.Tone.Bass, p.Tone.Loudness, p.Fx.VirtualBass.Strength));
    }

    [Fact]
    public void AnAmountAlreadyChosenIsKept()
    {
        var p = new Profile { Tone = new ToneConfig { Warmth = 80 } };
        Assert.Equal(80, CardState.Set("warmth", p, true).Tone.Warmth);
    }

    [Fact]
    public void NightModeAloneCountsAsOn()
    {
        var p = new Profile { Tone = new ToneConfig { Night = true } };
        Assert.True(CardState.IsOn("comp", p));
        Assert.Equal(0, CardState.Set("comp", p, true).Tone.Dynamics);
    }

    [Fact]
    public void FilesAndProfilesMustBePickedFirst()
    {
        var p = new Profile();
        Assert.False(CardState.IsOn("ddc", p));
        Assert.False(CardState.IsOn("autoeq", p));
        Assert.True(CardState.NeedsPick("ddc", p));
        Assert.True(CardState.NeedsPick("autoeq", p));
        Assert.True(CardState.NeedsPick("convolver", p));
        Assert.True(CardState.IsOn("ddc", p, hasDdc: true));
        Assert.True(CardState.IsOn("autoeq", p, hasAutoEq: true));
        var chosen = CardState.Set("convolver", p with { Capture = p.Capture with { ConvolverFile = "builtin:Church.flac" } }, true);
        Assert.True(CardState.IsOn("convolver", chosen));
        Assert.False(CardState.NeedsPick("convolver", chosen));
    }
}
