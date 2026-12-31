using System.Globalization;
using System.Text.Json.Nodes;

namespace Tone.Core;

/// <summary>Brings the settings.json of Tone 0.2 into the per-output profiles. Runs once; the old file is kept beside it.</summary>
public static class Migration
{
    public const string Backup = "settings-0.2.backup.json";
    private const string Done = "migrated-0.2";

    // the band centres FxSound's equalizer used for each band count
    private static float[] Bands(int count) => count switch
    {
        5 => [62.5f, 250f, 1000f, 4000f, 16000f],
        10 => [62.5f, 115.734f, 214.311f, 396.85f, 734.867f, 1360.79f, 2519.84f, 4666.12f, 8640.48f, 16000f],
        15 => [25f, 40f, 63f, 100f, 160f, 250f, 400f, 630f, 1000f, 1600f, 2500f, 4000f, 6300f, 10000f, 16000f],
        20 => [20f, 31.5f, 40f, 63f, 80f, 125f, 160f, 250f, 315f, 500f, 630f, 1000f, 1250f, 2000f, 2500f, 4000f, 5000f, 8000f, 10000f, 16000f],
        31 => Iso,
        _ => Enumerable.Range(0, count).Select(i => (float)(62.5 * Math.Pow(256, count == 1 ? 0 : i / (double)(count - 1)))).ToArray(),
    };

    private static readonly float[] Iso =
    [
        20, 25, 31.5f, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800,
        1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 16000, 20000,
    ];

    private sealed record Old(Profile Profile, AutoEqProfile? AutoEq, IReadOnlyList<string> Notes);

    /// <param name="endpoints">The outputs Windows knows, by id and name.</param>
    /// <returns>What was done, one line each; empty when there was nothing to migrate.</returns>
    public static List<string> Run(string dataFolder, string userFolder, IReadOnlyList<(string Id, string Name)> endpoints)
    {
        var log = new List<string>();
        var marker = Path.Combine(dataFolder, Done);
        if (File.Exists(marker)) return log;
        var backup = Path.Combine(dataFolder, Backup);
        var settings = Path.Combine(dataFolder, "settings.json");
        var source = File.Exists(backup) ? backup : settings;
        if (!File.Exists(source) || Json.TryParse(File.ReadAllText(source)) is not { } old ||
            (old.OptObject("Global") == null && old.OptObject("Outputs") == null)) return log;
        if (source == settings) File.Copy(settings, backup);
        log.Add($"Settings of the older version found; a copy is kept as {Backup}");

        var store = new ProfileStore(dataFolder, userFolder);
        var global = Convert(old.OptObject("Global") ?? new JsonObject());
        if (!store.HasFile(null))
        {
            store.Import(null, global.Profile, null);
            log.Add("Global settings moved");
        }
        log.AddRange(global.Notes.Select(n => "Global: " + n));

        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, node) in old.OptObject("Outputs") ?? [])
        {
            if (node is not JsonObject o || o.OptBoolean("LinkGlobal", true)) continue;
            own.Add(id);
            var name = endpoints.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).Name ?? "";
            var c = Convert(o);
            var key = ProfileStore.OldKey(id);
            // a correction chosen for one output says it is a pair of headphones
            store.Import(key, c.Profile, c.AutoEq == null ? null : DeviceClass.Headphones);
            if (c.AutoEq != null) store.SaveAutoEq(key, name, c.AutoEq);
            log.Add($"{(name.Length > 0 ? name : id)}: own settings moved");
            log.AddRange(c.Notes.Select(n => $"{(name.Length > 0 ? name : id)}: {n}"));
        }
        // corrections belong to outputs now: the global one goes to every output that was linked
        if (global.AutoEq != null)
            foreach (var (id, name) in endpoints.Where(e => !own.Contains(e.Id)))
                store.SaveAutoEq(ProfileStore.OldKey(id), name, global.AutoEq);

        ImportUserPresets(userFolder, log);
        File.WriteAllText(marker, DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
        return log;
    }

    private static void ImportUserPresets(string userFolder, List<string> log)
    {
        var dir = Path.Combine(userFolder, "Presets");
        if (!Directory.Exists(dir)) return;
        var count = 0;
        foreach (var file in Directory.GetFiles(dir, "*.fac"))
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            if (new FileInfo(file).Length > PresetFile.MaxBytes || PresetFile.FromFac(File.ReadAllText(file), stem) is not { } p) continue;
            var target = Path.Combine(dir, (PresetFile.Clean(p.Name) is { Length: > 0 } n ? n : stem) + PresetFile.Extension);
            if (File.Exists(target)) continue;
            Store.Write(target, PresetFile.Write(p.Name, p.Profile));
            count++;
        }
        if (count > 0) log.Add($"{count} of your presets converted with their EQ only; FxSound's effects were dropped");
    }

    private static float[] Floats(JsonObject o, string key) =>
        o.OptArray(key)?.Select(x => (float)(Json.AsDouble(x) ?? 0)).Select(x => float.IsFinite(x) ? x : 0f).ToArray() ?? [];

    private static Old Convert(JsonObject o)
    {
        var notes = new List<string>();
        var gains = Floats(o, "EqGains");
        var depth = Math.Clamp(o.OptFloat("EqDepth", 1), 0f, 2f);
        var p = gains.Length > 0 ? WindowsStart.WithCurve(Bands(gains.Length), gains.Select(g => g * depth).ToArray()) : WindowsStart.Profile;

        // the old balance was a cut in dB on the far side
        var db = Math.Clamp(o.OptFloat("Balance", 0), -12f, 12f);
        var balance = Math.Sign(db) * J.Round(100 * (1 - Math.Pow(10, -Math.Abs(db) / 20)));

        var on = o.OptArray("PostOn")?.Select(x => x?.ToJsonString() == "true").ToArray() ?? [];
        var prm = o.OptArray("PostParams");
        float Param(int fx, int i, float d) =>
            prm != null && fx < prm.Count && prm[fx] is JsonArray a && i < a.Count && Json.AsDouble(a[i]) is { } v && double.IsFinite(v) ? (float)v : d;
        bool Post(int i, bool d = false) => i < on.Length ? on[i] : d;

        p = p with { Tone = p.Tone with { Balance = balance, Limiter = Post(4, true) } };
        var mix = Math.Clamp(Param(0, 0, .25f), 0f, 1f);
        if (Post(0) && mix > 0f)
        {
            float size = Math.Clamp(Param(0, 1, .5f), 0f, 1f), damp = Math.Clamp(Param(0, 2, .5f), 0f, 1f);
            var controls = RoomPreset.Hall.Controls() with { Size = size, Decay = .25f + .5f * size, Damping = damp, Wet = .85f };
            // the two reverbs differ: this puts the old default mix near the level of the phone's rooms
            p = p with
            {
                Space = p.Space with { Room = RoomPreset.Hall, Controls = controls, Amount = J.Round(40 + 60 * mix), PresetId = null },
                Switches = p.Switches with { Reverb = true },
            };
        }
        if (Post(1))
            p = p with { Switches = p.Switches with { Crossfeed = true }, Capture = p.Capture with { CrossfeedMode = Param(1, 0, .5f) <= .5f ? 0 : 1 } };
        if (Post(2))
            p = p with { Switches = p.Switches with { Widen = true }, Capture = p.Capture with { Widen = J.Round(100 * Math.Clamp(Param(2, 0, .5f), 0f, 1f)) } };
        if (Post(3)) notes.Add("the old compressor has no equivalent and is off");
        var fx = o.OptArray("EffectOn");
        if (fx != null && fx.Any(x => x?.ToJsonString() == "true")) notes.Add("FxSound's effects (clarity, ambience, surround, dynamic boost, bass) were dropped");

        AutoEqProfile? auto = null;
        var curve = Floats(o, "AutoEqCorrection");
        if (o.OptBoolean("AutoEqOn", false) && curve.Length == Iso.Length)
        {
            var at1k = curve[17];
            var want = curve.Select(v => v - at1k).ToArray();
            var name = o["AutoEqName"] == null ? "Headphone correction" : o.OptString("AutoEqName");
            auto = new AutoEqProfile(name, "Tone 0.2", "", Math.Clamp(o.OptFloat("AutoEqPreamp", 0), -20f, 0f), Fit(want), true);
        }
        return new Old(p, auto, notes);
    }

    /// <summary>Peak filters at the third-octave centres, solved until their sum follows the old correction curve.</summary>
    public static EqList<ParamFilter> Fit(IReadOnlyList<float> want)
    {
        const float q = 3f;
        var n = Math.Min(want.Count, Iso.Length);
        var g = want.Take(n).Select(v => v * .5f).ToArray();
        for (var pass = 0; pass < 60; pass++)
        {
            var k = Enumerable.Range(0, n).Select(i => Biquad.Coeffs(FilterType.Pk, Iso[i], g[i], q)).ToArray();
            for (var i = 0; i < n; i++)
            {
                var got = 0f;
                foreach (var c in k) got += Biquad.MagDb(c, Iso[i]);
                g[i] = Math.Clamp(g[i] + .35f * (want[i] - got), -30f, 30f);
            }
        }
        return Enumerable.Range(0, n).Select(i => new ParamFilter(FilterType.Pk, Iso[i], J.Round(g[i] * 100) / 100f, q)).ToEqList();
    }
}
