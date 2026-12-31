using System.Text.Json.Nodes;

namespace Tone.Core.Tests;

/// <summary>Windows' own rules: the curve and the parametric bands add up, Depth on a custom curve, EQ presets, the surround band.</summary>
public class CurveAndPresetTests
{
    private static readonly ParametricConfig OneBand = new(true, new[] { new PeqBand(PeqType.Peak, 1000, -3, 1) }.ToEqList());

    private static Profile WithCurveAndBands(int depth) => new()
    {
        Tone = new ToneConfig { Shape = EqShape.V, Base = EqShape.V, Depth = depth, Gains = EqMath.ShapeGains(EqShape.V, depth), Bass = 0, Loudness = 0 },
        Fx = new EffectsConfig { Parametric = OneBand },
    };

    [Fact]
    public void TheCurveAndTheBandsAddUpOnlyWhereAsked()
    {
        var p = WithCurveAndBands(60);
        Assert.All(EqLayers.Compute(p, null).User, x => Assert.Equal(0f, x));
        var both = EqLayers.Compute(p, null, additive: true);
        Assert.Equal(Layers.UserCurve(p.Tone.Gains), both.User);
        Assert.Equal(both.User[0] + both.Parametric[0], both.Sum[0], 3);
        var shallow = EffectPlan.Build(WithCurveAndBands(30), additive: true);
        var deep = EffectPlan.Build(WithCurveAndBands(90), additive: true);
        Assert.True(deep.EqGains[0] - shallow.EqGains[0] > 3f);
        Assert.Equal(EffectPlan.Build(WithCurveAndBands(30)).EqGains, EffectPlan.Build(WithCurveAndBands(90)).EqGains);
    }

    [Fact]
    public void DepthScalesTheShapeAndTheDrawnCurve()
    {
        var v = new ToneConfig().WithDepth(30);
        Assert.Equal(EqMath.ShapeGains(EqShape.V, 30), v.Gains);
        var drawn = new[] { 4f, 0, -6, 0, 2, 0, 0, 0, 0, 8 }.ToEqList();
        var custom = new ToneConfig { Shape = EqShape.Custom, Gains = drawn };
        Assert.Equal(100, custom.ShownDepth);
        var half = custom.WithDepth(50);
        Assert.Equal(EqShape.Custom, half.Shape);
        Assert.Equal(2f, half.Gains[0]);
        Assert.Equal(50, half.ShownDepth);
        Assert.Equal(drawn, half.WithDepth(0).WithDepth(100).Gains);
        // the same after saving
        Assert.Equal(half, ProfileJson.FromJson(ProfileJson.ToJson(new Profile { Tone = half }).ToJsonString()).Tone);
        // a point moved afterwards: what is there now counts as drawn
        var moved = half with { Gains = half.Gains.Select((g, i) => i == 0 ? 5f : g).ToEqList() };
        Assert.Equal(100, moved.ShownDepth);
        Assert.Equal(moved.Gains, moved.DrawnCurve);
        var flat = new ToneConfig { Shape = EqShape.Flat, Gains = EqMath.ShapeGains(EqShape.Flat, 0) };
        Assert.False(flat.HasDepth);
        Assert.Same(flat, flat.WithDepth(80));
    }

    [Fact]
    public void ProfilesFromBeforeKeepTheirSoundWhenParametricWasOn()
    {
        var p = WithCurveAndBands(71);
        var old = ProfileJson.FromStored(ProfileJson.ToJson(p));
        Assert.Equal(EqShape.Flat, old.Tone.Shape);
        Assert.All(old.Tone.Gains, g => Assert.Equal(0f, g));
        Assert.Equal((EqShape.V, 71), (old.Tone.Base, old.Tone.Depth));
        Assert.Equal(EqLayers.Compute(p, null).Sum, EqLayers.Compute(old, null, additive: true).Sum);
        Assert.Equal(p.Tone, ProfileJson.FromStored(ProfileJson.ToStored(p)).Tone);
        var off = p with { Fx = p.Fx with { Parametric = OneBand with { On = false } } };
        Assert.Equal(off.Tone, ProfileJson.FromStored(ProfileJson.ToJson(off)).Tone);
        // preset files and phone files go the same way
        Assert.Equal(EqShape.Flat, PresetFile.Read(ProfileJson.ToJson(p).ToJsonString())!.Value.Profile.Tone.Shape);
        Assert.Equal(EqShape.V, PresetFile.Read(PresetFile.Write("Mine", p))!.Value.Profile.Tone.Shape);
    }

    [Fact]
    public void TheStoreWritesTheMarker()
    {
        var dir = Directory.CreateTempSubdirectory("tone-add").FullName;
        try
        {
            var store = new ProfileStore(dir, dir);
            File.WriteAllText(Path.Combine(dir, "profiles", "Global.json"), ProfileJson.ToJson(WithCurveAndBands(71)).ToJsonString());
            var loaded = store.Load("speaker:x", DeviceClass.Speaker);
            Assert.Equal(EqShape.Flat, loaded.Tone.Shape);
            store.Save("speaker:x", loaded with { Tone = loaded.Tone with { Shape = EqShape.V, Gains = EqMath.ShapeGains(EqShape.V, 71) } });
            Assert.Equal(EqShape.V, store.Load("speaker:x", DeviceClass.Speaker).Tone.Shape);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void EqPresetsAreInRangeAndUnlikeOneAnother()
    {
        Assert.Equal(16, EqPresets.All.Count);
        Assert.Equal(16, EqPresets.All.Select(p => p.Id).Distinct().Count());
        foreach (var p in EqPresets.All)
        {
            Assert.InRange(p.Bands.Count, 3, 6);
            foreach (var b in p.Bands)
            {
                Assert.InRange(b.GainDb, -4f, 6f);
                Assert.InRange(b.Q, .6f, 1.4f);
                Assert.Equal(b, b.Clamped());
            }
        }
        var curves = EqPresets.All.Select(p => (p.Name, Db: Parametric.ToGrid(new ParametricConfig(true, p.Bands)))).ToList();
        for (var i = 0; i < curves.Count; i++)
            for (var j = i + 1; j < curves.Count; j++)
                Assert.True(curves[i].Db.Zip(curves[j].Db, (a, b) => Math.Abs(a - b)).Max() >= 1.5f, $"{curves[i].Name} and {curves[j].Name} are alike");
    }

    [Fact]
    public void ChoosingAnEqPresetKeepsTheOwnBands()
    {
        var own = OneBand with { On = false };
        var rnb = EqPresets.Apply(own, EqPresets.Find("rnb"));
        Assert.True(rnb.On);
        Assert.Equal("R&B", EqPresets.NameOf(rnb));
        var edited = rnb with { Bands = rnb.Bands.Take(2).ToEqList() };
        Assert.Equal("R&B, edited", EqPresets.NameOf(edited));
        var rock = EqPresets.Apply(edited, EqPresets.Find("rock"));
        var back = EqPresets.Apply(rock, null);
        Assert.Equal(own.Bands, back.Bands);
        Assert.Equal(EqPresets.OwnName, EqPresets.NameOf(back));
        var fx = new EffectsConfig { Parametric = edited };
        Assert.Equal(edited, FxJson.FromJson((JsonObject)JsonNode.Parse(FxJson.ToJson(fx).ToJsonString())!).Parametric);
    }

    [Fact]
    public void TheSurroundBandFollowsTheEffects()
    {
        SurroundLook Look(Profile p, float depth = 0) => SurroundLook.Of(p, EffectPlan.Build(p, routeKey: "r"), depth);
        var off = new Profile { Switches = new Switches(Space: false) };
        Assert.True(Look(off).Nothing);
        var room = new Profile { Switches = new Switches(Virtualizer: false) };
        var more = room with { Space = room.Space with { Amount = 100 } };
        Assert.True(Look(more).Halo > Look(room with { Space = room.Space with { Amount = 30 } }).Halo);
        var studio = room with { Fx = room.Fx with { Reverb = new ReverbEngineConfig(18, true) } };
        Assert.True(Look(studio).Halo > Look(studio with { Fx = room.Fx with { Reverb = new ReverbEngineConfig(7, true) } }).Halo);
        var wide = off with { Switches = new Switches(Reverb: false, Virtualizer: false, Widen: true) };
        Assert.True(Look(wide).Outline > 0 && Look(wide).Halo == 0);
        Assert.True(Look(wide, .5f).Outline > Look(wide).Outline);
    }
}
