namespace Tone.Core.Tests;

public sealed class ReleaseTests : IDisposable
{
    private const string Phones = "{0.0.0.00000000}.{11111111-aaaa-bbbb-cccc-000000000001}";
    private const string Speakers = "{0.0.0.00000000}.{22222222-aaaa-bbbb-cccc-000000000002}";
    private const string Linked = "{0.0.0.00000000}.{33333333-aaaa-bbbb-cccc-000000000003}";
    private static readonly (string, string)[] Endpoints = [(Phones, "Headphones (WH-1000XM4)"), (Speakers, "Desk speakers"), (Linked, "Buds")];

    private readonly string _dir = Directory.CreateTempSubdirectory("tone-release-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    private static string Base(params string[] parts) => Path.Combine([AppContext.BaseDirectory, .. parts]);
    private static RouteInfo Headphones(string id) => new(DeviceClass.Headphones, "Wired", "Headphones", id);
    private static RouteInfo Speaker(string id) => new(DeviceClass.Speaker, "speaker", "Desk speakers", id);

    private List<string> Migrate(string sample)
    {
        File.Copy(Base("Reference", sample), Path.Combine(_dir, "settings.json"), true);
        return Migration.Run(_dir, _dir, Endpoints);
    }

    [Fact]
    public void AFreshOutputIsFlatWithOnlyTheLimiter()
    {
        var p = new ProfileStore(_dir, _dir).Load("speaker:x", DeviceClass.Speaker);
        var plan = EffectPlan.Build(p, cls: DeviceClass.Speaker);
        Assert.Null(plan.Reverb);
        Assert.Null(plan.Virt);
        Assert.Null(plan.LoudnessMb);
        Assert.All(plan.EqGains, g => Assert.Equal(0f, g));
        Assert.All(plan.InputGainsDb, g => Assert.Equal(0f, g));
        Assert.False(plan.Mbc.On);
        Assert.True(plan.Limiter);
        Assert.False(p.Switches.Crossfeed || p.Switches.Widen || p.Switches.Convolver);
    }

    [Fact]
    public void AnUntouchedOldInstallStaysNeutral()
    {
        Assert.NotEmpty(Migrate("settings-0.2.1-fresh.json"));
        var store = new ProfileStore(_dir, _dir);
        Assert.Equal(WindowsStart.Profile, store.Load("Wired:" + Phones, DeviceClass.Headphones));
        Assert.True(File.Exists(Path.Combine(_dir, Migration.Backup)));
    }

    [Fact]
    public void OldSettingsCarryOver()
    {
        var log = Migrate("settings-0.2.1-used.json");
        var store = new ProfileStore(_dir, _dir);

        var g = store.Load("Wired:" + Linked, DeviceClass.Headphones);
        Assert.True(store.Linked("Wired:" + Linked));
        // half depth of +6 at 62.5 Hz
        Assert.Equal(3f, g.Tone.Gains[0]);
        Assert.Equal(EqShape.Custom, g.Tone.Shape);
        Assert.Equal(50, g.Tone.Balance);
        Assert.False(g.Tone.Limiter);
        Assert.True(g.Switches.Reverb);
        Assert.False(g.Switches.Virtualizer);
        Assert.Equal(55, g.Space.Amount);
        Assert.Equal(.6f, g.Space.Controls.Size);
        Assert.Equal(.3f, g.Space.Controls.Damping);
        Assert.True(g.Switches.Crossfeed);
        Assert.Equal(1, g.Capture.CrossfeedMode);
        Assert.True(g.Switches.Widen);
        Assert.Equal(40, g.Capture.Widen);
        Assert.Contains(log, l => l.Contains("FxSound"));
        Assert.Contains(log, l => l.Contains("compressor"));

        var auto = store.AutoEqFor(Headphones(Linked));
        Assert.NotNull(auto);
        Assert.Equal("Sony WH-1000XM4", auto.Profile.Name);
        Assert.Equal(-5.5f, auto.Profile.PreampDb);
        Assert.Null(store.AutoEqFor(Speaker(Linked)));

        var key = "speaker:" + Speakers;
        Assert.False(store.Linked(key));
        Assert.Equal(DeviceClass.Headphones, store.ClassOverride(key));
        var own = store.Load(key, DeviceClass.Speaker);
        // the 31-band curve read at the new centres: -3 dB sat on 1 kHz
        Assert.Equal(-3f, own.Tone.Gains[5]);
        Assert.Equal(-75, own.Tone.Balance);
        Assert.True(own.Tone.Limiter);
        Assert.False(own.Switches.Reverb || own.Switches.Crossfeed || own.Switches.Widen);
        Assert.Equal("Moondrop Aria", store.AutoEqFor(Headphones(Speakers))!.Profile.Name);
    }

    [Fact]
    public void TheHeadphoneCurveSurvivesAsFilters()
    {
        var want = Enumerable.Range(0, 31).Select(i => (float)Math.Round(5 * Math.Sin(i * 0.35) - (i > 24 ? 3 : 0), 1)).ToArray();
        var filters = Migration.Fit(want);
        var worst = filters.Select((f, i) => Math.Abs(filters.Sum(x => Biquad.MagDb(x, f.Fc)) - want[i])).Max();
        Assert.True(worst < .5f, $"worst error {worst:0.00} dB");
    }

    [Fact]
    public void MigrationRunsOnceAndForgetRemovesWhatItBrought()
    {
        Migrate("settings-0.2.1-used.json");
        var store = new ProfileStore(_dir, _dir);
        var key = "speaker:" + Speakers;
        store.Forget(key);
        Assert.True(store.Linked(key));
        Assert.Null(store.AutoEqFor(Headphones(Speakers)));
        store.SaveAutoEq("Wired:" + Linked, "Buds", null);
        Assert.Null(store.AutoEqFor(Headphones(Linked)));
        Assert.Empty(Migration.Run(_dir, _dir, Endpoints));
    }

    [Fact]
    public void NewSettingsAreNotMigrated()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"Power\":true,\"PresetByOutput\":{}}");
        Assert.Empty(Migration.Run(_dir, _dir, Endpoints));
        Assert.False(File.Exists(Path.Combine(_dir, Migration.Backup)));
    }

    [Fact]
    public void OwnFacPresetsAreConverted()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, "Presets")).FullName;
        File.Copy(Base("Factsoft", "3.fac"), Path.Combine(dir, "mine.fac"));
        Migrate("settings-0.2.1-fresh.json");
        Assert.True(File.Exists(Path.Combine(dir, "Voice" + PresetFile.Extension)));
    }

    [Fact]
    public void FactoryPresetsMatchTheFacFiles()
    {
        var write = Environment.GetEnvironmentVariable("TONE_WRITE_PRESETS");
        var names = new List<string>();
        foreach (var fac in Directory.GetFiles(Base("Factsoft"), "*.fac"))
        {
            var p = PresetFile.FromFac(File.ReadAllText(fac), Path.GetFileNameWithoutExtension(fac))!.Value;
            names.Add(p.Name);
            var text = PresetFile.Write(p.Name, p.Profile);
            if (write != null) File.WriteAllText(Path.Combine(write, p.Name + PresetFile.Extension), text);
            else Assert.Equal(text, File.ReadAllText(Base("Assets", "Presets", p.Name + PresetFile.Extension)));
        }
        Assert.Equal(13, names.Distinct().Count());
    }

    [Fact]
    public void APresetFileRoundTripsAndOtherJsonIsRefused()
    {
        var p = EffectStyle.All[1].Apply(WindowsStart.Profile);
        var read = PresetFile.Read(PresetFile.Write("Mine", p))!.Value;
        Assert.Equal("Mine", read.Name);
        Assert.Equal(p with { Style = null }, read.Profile with { Style = null });
        // the phone's own settings JSON has no name
        var phone = PresetFile.Read(ProfileJson.ToJson(new Profile()).ToJsonString())!.Value;
        Assert.Null(phone.Name);
        Assert.Equal(new Profile(), phone.Profile);
        Assert.Null(PresetFile.Read("{\"a\":1}"));
        Assert.Null(PresetFile.Read("not json"));
    }

    [Theory]
    [InlineData("0.3.0", "0.3.0.41", true, true)]
    [InlineData("0.3.0", "0.3.0.0", false, false)]
    [InlineData("0.3.1", "0.3.0.41", true, true)]
    [InlineData("0.2.1", "0.3.0.41", true, false)]
    [InlineData("0.3.0", "0.2.1.0", false, true)]
    public void TestBuildsComeBeforeTheirRelease(string release, string current, bool test, bool newer) =>
        Assert.Equal(newer, Versions.Newer(Version.Parse(release), Version.Parse(current), test));
}
