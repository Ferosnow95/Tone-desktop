using static Tone.Core.Tests.Ref;

namespace Tone.Core.Tests;

public class ParityText
{
    private static readonly JsonObject R = Load("text");
    private static JsonNode? Ddc(DdcData? d) => d == null ? null : new JsonObject
    {
        ["name"] = d.Name, ["sr"] = d.SampleRate, ["sections"] = d.Sections, ["gains"] = Arr(d.Gains), ["text"] = d.Text,
    };

    [Fact]
    public void AutoEqText()
    {
        foreach (var c in R["parametricText"].Objects())
        {
            var p = AutoEqParser.Parse(c["text"].S());
            var got = new JsonObject
            {
                ["text"] = c["text"].S(), ["preamp"] = p is { } a ? Num(a.Preamp) : null,
                ["filters"] = p is { } b ? ProfileJson.AutoEq(new AutoEqProfile("", "", "", 0f, b.Filters))["filters"]!.DeepClone() : null,
            };
            // a missing result is stored as absent keys by the exporter
            if (p == null) { got.Remove("preamp"); got.Remove("filters"); got["preamp"] = null; got["filters"] = null; }
            Same(c, got);
        }
    }

    [Fact]
    public void AutoEqIndex()
    {
        var x = R["index"]!.AsObject();
        var all = AutoEqParser.ParseIndex(x["text"].S());
        Same(x["entries"], List(all, e => new JsonArray(e.Name, e.RawPath, e.Source, e.Form, e.Detail, e.Path, e.Sub, AutoEqParser.ProfileUrl(e))));
        Same(x["url"], AutoEqParser.IndexUrl);
        foreach (var s in x["search"].Objects())
            Same(s["names"], List(AutoEqParser.Search(all, s["q"].S()), e => e.Name), "search " + s["q"].S());
        foreach (var p in R["pct"]!.AsArray())
        {
            var s = p![0].S();
            Same(p, new JsonArray(s, Pct.Encode(s), Pct.Decode(s), Pct.Decode(Pct.Encode(s))), "pct " + s);
        }
    }

    [Fact]
    public void Vdc()
    {
        var n = 0;
        foreach (var c in R["vdc"].Objects())
        {
            var d = Ddc(DdcParser.Parse(c["name"].S(), c["text"].S()));
            Same(c["r"], d, $"vdc {n++} {c["name"].S()}");
        }
    }

    [Fact]
    public void DdcList()
    {
        var x = R["ddcIndex"]!.AsObject();
        var all = DdcIndex.Parse(File.ReadAllText(Path.Combine(Assets, "ddc_index.txt")));
        Assert.Equal(x["count"].I(), all.Count);
        Same(x["some"], List(all.Where((_, i) => i % 37 == 0), e => new JsonArray(e.Name, e.Repo, e.Path, e.Sub, DdcIndex.Url(e))));
        foreach (var s in x["search"].Objects()) Same(s["names"], List(DdcIndex.Search(all, s["q"].S(), 12), e => e.Name), "search " + s["q"].S());
        Same(x["tree"], List(DdcIndex.ParseTree("""{"tree":[{"type":"blob","path":"a/b.VDC"},{"type":"tree","path":"c.vdc"},{"type":"blob","path":"d.txt"},{"type":"blob","path":"e.vdc"}]}"""), p => p));
        Same(x["broken"], List(DdcIndex.ParseTree("nope"), p => p));
    }

    [Fact]
    public void EveryBundledScriptParsesAndApplies()
    {
        var cases = R["eel"].Objects().ToList();
        Assert.True(cases.Count >= EelCatalog.All.Count + 2);
        foreach (var c in cases)
        {
            var id = c["id"].S();
            var text = c["text"] is { } t ? t.S() : ParityProfiles.Scripts.Value[id];
            var s = EelParser.Parse(text);
            Assert.Equal(c["desc"].S(), s.Description);
            Same(c["params"], List(s.Params, p =>
            {
                var o = new JsonObject
                {
                    ["key"] = p.Key, ["label"] = p.Label, ["def"] = p.Default is { } d ? Num(d) : null, ["value"] = Num(p.Value), ["min"] = Num(p.Min),
                    ["max"] = Num(p.Max), ["step"] = Num(p.Step), ["options"] = List(p.Options, x => x), ["isInt"] = p.IsInt, ["format"] = p.Format(p.Value),
                };
                return o;
            }), id);
            var values = c["values"]!.AsObject().ToDictionary(p => p.Key, p => p.Value.F());
            var applied = EelParser.Apply(text, values);
            Assert.True(c["length"].I() == applied.Length && c["hash"].I() == Hash(applied), $"apply differs for {id}");
        }
    }

    [Fact]
    public void HearingFiltersStaircaseToneAndStore()
    {
        foreach (var c in R["hearing"].Objects())
        {
            var (l, r) = Hearing.Filters(new HearingResult(c["l"].Floats().ToEqList(), c["r"].Floats().ToEqList()), c["s"].F());
            Same(c["left"], List(l, k => Arr(k)));
            Same(c["right"], List(r, k => Arr(k)));
        }
        foreach (var c in R["staircase"].Objects())
        {
            var s = new HearingStaircase();
            foreach (var step in c["steps"]!.AsArray())
            {
                Assert.False(s.Done);
                Assert.Equal(step![1].F(), s.LevelDb);
                Assert.Equal(step[2].F(), s.Freq);
                Assert.Equal(step[3].B(), s.RightEar);
                if (step[0].I() == 2) s.Skip(); else s.Answer(step[0].I() == 1);
            }
            Assert.True(s.Done);
            Same(c["left"], Arr(s.Result().Left));
            Same(c["right"], Arr(s.Result().Right));
        }
        var tone = new HearingTone();
        foreach (var c in R["tone"].Objects())
        {
            tone.Freq = c["freq"].F(); tone.LevelDb = c["db"].F(); tone.RightEar = c["right"].B();
            var buf = new float[24000];
            tone.Fill(buf, 12000);
            Same(c["samples"], Arr(Enumerable.Range(0, 400).Select(i => buf[i * 60 + (tone.RightEar ? 1 : 0)])));
        }
        var h = R["hearingStore"]!.AsObject();
        var saved = HearingStore.FromJson(h["saved"].S());
        Same(Json.Parse(h["saved"].S()), Json.Parse(HearingStore.ToJson(saved)));
        Assert.Equal(h["broken"].I(), HearingStore.FromJson("{x").Count);
        Same(Json.Parse(h["short"].S()), Json.Parse(HearingStore.ToJson(HearingStore.FromJson("""{"a":{"l":[1,99,-3],"r":["2"],"device":"d"}}"""))));
    }

    [Fact]
    public void SavedOutputs()
    {
        var x = R["stores"]!.AsObject();
        var auto = AutoEqStore.FromJson(x["autoEq"].S());
        var ddc = DdcStore.FromJson(x["ddc"].S());
        Same(Json.Parse(x["autoEq"].S()), Json.Parse(AutoEqStore.ToJson(auto)));
        Same(Json.Parse(x["ddc"].S()), Json.Parse(DdcStore.ToJson(ddc)));
        foreach (var r in x["routes"].Objects())
        {
            var route = new RouteInfo(r["cls"].S() == "HEADPHONES" ? DeviceClass.Headphones : DeviceClass.Speaker, r["kind"].S(), r["name"].S(), r["address"].S());
            Assert.Equal(r["key"].S(), route.Key);
            Assert.Equal(r["autoEq"]?.S(), AutoEqStore.Lookup(auto, route)?.Key);
            Assert.Equal(r["ddc"]?.S(), DdcStore.Lookup(ddc, route)?.Key);
        }
    }

    [Fact]
    public void BundledData()
    {
        var x = R["catalog"]!.AsObject();
        Same(x["groups"], List(EelCatalog.Groups, g => g));
        Same(x["scripts"], List(EelCatalog.All, s => new JsonArray(s.Id, s.Name, s.Blurb, s.Hidden, s.Group)));
        Assert.Equal(31, EelCatalog.All.Count(s => !s.Hidden));
        Same(R["rooms"], List(Enum.GetValues<RoomPreset>(), r => new JsonObject { ["name"] = J.Name(r), ["label"] = r.Label(), ["controls"] = ProfileJson.Controls(r.Controls()) }));
        Same(R["spaces"], List(SpaceConfig.Presets, s => new JsonObject
        {
            ["saved"] = ProfileJson.ToJson(new Profile { Space = new SpaceConfig().WithPreset(s) }), ["id"] = s.Id, ["label"] = s.Label,
        }));
        Same(R["styles"], List(EffectStyle.All, s => new JsonObject
        {
            ["id"] = s.Id, ["label"] = s.Label, ["blurb"] = s.Blurb, ["saved"] = ProfileJson.ToJson(s.Apply(new Profile()) with { Style = s.Id }),
        }));
        Same(R["defaults"], ProfileJson.ToJson(new Profile()));
        Same(R["engineReverbs"], List(EffectsConfig.EngineReverbs, e => new JsonArray(e.Id, e.Name)));
        Same(R["crossfeed"], List(CaptureFx.CrossfeedModes, m => m));
        IEnumerable<string>[] labels =
        [
            Enum.GetValues<PeqType>().Select(v => v.Label()), Enum.GetValues<PeqChannel>().Select(v => v.Label()), Enum.GetValues<FilterType>().Select(v => v.Label()),
            Enum.GetValues<SafetyMode>().Select(v => v.Label()), Enum.GetValues<IrMode>().Select(v => v.Label()), Enum.GetValues<FxId>().Select(v => v.Label()),
            Enum.GetValues<Toggle>().Select(v => v.Label()), Enum.GetValues<DeviceClass>().Select(v => v.Label()), Enum.GetValues<VirtMode>().Select(v => v.Label()),
            Enum.GetValues<EqShape>().Select(v => v.Label()),
        ];
        Same(R["labels"], List(labels, l => List(l, s => s)));
    }

    [Fact]
    public void NumbersAreWrittenAsJavaWritesThem()
    {
        foreach (var c in R["format"].Objects())
        {
            var v = c["v"].F();
            // the sign of a zero is lost in the reference's number, not in its text
            if (v == 0f && c["str"].S().StartsWith('-')) v = -0f;
            Assert.Equal(c["one"].S(), J.F(v, 1));
            Assert.Equal(c["two"].S(), J.F(v, 2));
            Assert.Equal(c["str"].S(), J.Str(v));
            Assert.Equal(c["dstr"].S(), J.Str((double)v));
        }
    }
}
