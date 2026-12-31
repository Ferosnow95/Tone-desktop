using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Tone.Core;

public sealed record LogEntry(long Ts, int? Session, string? Pkg, string Kind, string Reason, string Detail = "")
{
    public string Line()
    {
        var t = DateTimeOffset.FromUnixTimeMilliseconds(Ts).ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
        var pkg = Pkg == null ? "" : string.Join(".", Pkg.Split('.').TakeLast(2));
        return $"{t}  {Kind.PadRight(9)} {(Session is { } s ? "s" + s : "-")} {pkg}  {Reason}{(Detail.Length > 0 ? $"  [{Detail}]" : "")}";
    }
}

/// <summary>Ring buffer of events, for the Pipeline screen and export.</summary>
public static class ReassertLog
{
    private const int Cap = 400;
    private static readonly Queue<LogEntry> Q = new();
    public static event Action? Changed;
    public static IReadOnlyList<LogEntry> Entries { get { lock (Q) return Q.ToList(); } }

    public static void Add(string kind, int? session, string? pkg, string reason, string detail = "")
    {
        lock (Q)
        {
            if (Q.Count >= Cap) Q.Dequeue();
            Q.Enqueue(new LogEntry(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), session, pkg, kind, reason, detail));
        }
        Changed?.Invoke();
    }
    public static void Clear() { lock (Q) Q.Clear(); Changed?.Invoke(); }
    public static string Export() => "Tone event log\n" + string.Join("\n", Entries.Select(e => e.Line()));
}

/// <summary>One parameter write, with the value read back straight afterwards.</summary>
public sealed record WriteRecord(
    long Ts, int Change, int Session, string Pkg, string Effect, string Param, string Written, string Rc, string Readback, bool Mismatch)
{
    public JsonObject ToJson() => new()
    {
        ["ts"] = Ts, ["change"] = Change, ["session"] = Session, ["pkg"] = Pkg, ["effect"] = Effect,
        ["param"] = Param, ["written"] = Written, ["rc"] = Rc, ["readback"] = Readback, ["mismatch"] = Mismatch,
    };
    public string Line() => $"#{Change} s{Session} {Effect}.{Param} = {Written} rc={Rc} readback={Readback}{(Mismatch ? "  MISMATCH" : "")}";
}

public sealed record SelfCheckResult(string Effect, double? BaselineDb, double? EffectDb, double? BaselineHz, double? EffectHz, int Samples, string Note)
{
    public double? DeltaDb => EffectDb - BaselineDb;
    public double? DeltaHz => EffectHz - BaselineHz;
    public JsonObject ToJson() => new()
    {
        ["effect"] = Effect, ["baselineRmsDb"] = BaselineDb, ["effectRmsDb"] = EffectDb, ["deltaRmsDb"] = DeltaDb,
        ["baselineCentroidHz"] = BaselineHz, ["effectCentroidHz"] = EffectHz, ["deltaCentroidHz"] = DeltaHz, ["samples"] = Samples, ["note"] = Note,
    };
}

public static class Diag
{
    private const int WriteCap = 6000, TraceCap = 3000;
    private static readonly Queue<WriteRecord> Writes = new();
    private static readonly Queue<string> Traces = new();
    private static readonly object Gate = new();
    private static string _lastReject = "";
    private static long _lastRejectAt;
    public static volatile bool Verbose;

    public static void Record(WriteRecord r)
    {
        lock (Gate)
        {
            if (Writes.Count >= WriteCap) Writes.Dequeue();
            Writes.Enqueue(r);
            if (Verbose) Trace("write   " + r.Line());
            var bad = (r.Rc != "0" && r.Rc != "true" && r.Param != "enabled") || r.Rc.StartsWith("exception", StringComparison.Ordinal) || r.Rc == "false";
            if (!bad) return;
            // a refused write is always shown as its own line, whatever the verbose setting
            var msg = $"{r.Effect}.{r.Param} = {r.Written} -> code {r.Rc}";
            var now = Environment.TickCount64;
            if (msg == _lastReject && now - _lastRejectAt < 2000) return;
            _lastReject = msg; _lastRejectAt = now;
            ReassertLog.Add("rejected", r.Session, r.Pkg, msg);
        }
    }

    public static void Trace(string line)
    {
        lock (Gate)
        {
            if (Traces.Count >= TraceCap) Traces.Dequeue();
            Traces.Enqueue($"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)}  {line}");
        }
    }

    public static List<WriteRecord> WriteRecords() { lock (Gate) return Writes.ToList(); }
    public static List<string> TraceLines() { lock (Gate) return Traces.ToList(); }

    /// <summary>Float or int readback agrees with what was written.</summary>
    public static bool Same(double a, double b, double tol = 0.06) => Math.Abs(a - b) <= tol;
}

/// <summary>Maps profile settings to what the stages actually receive; used by the export and the change log.</summary>
public static class DiagJson
{
    private static JsonNode F(float v) => JsonValue.Create(v);
    private static JsonNode F(double v) => JsonValue.Create(v);

    public static JsonObject Mapped(Profile p)
    {
        var plan = EffectPlan.Build(p);
        var bd = plan.Breakdown;
        var bands = new JsonArray();
        for (var i = 0; i < Grid.N; i++)
            bands.Add(new JsonObject
            {
                ["hz"] = F(Grid.Centers[i]), ["upperEdgeHz"] = F(plan.EqEdges[i]),
                ["userDb"] = F(bd?.User[i] ?? 0f), ["bassShelfDb"] = F(bd?.Bass[i] ?? 0f), ["autoEqDb"] = F(bd?.AutoEq[i] ?? 0f),
                ["targetDb"] = F(bd?.Target[i] ?? 0f), ["tiltDb"] = F(bd?.Tilt[i] ?? 0f), ["ddcDb"] = F(bd?.Ddc[i] ?? 0f),
                ["appliedDb"] = F(plan.EqGains[i]), ["postDb"] = F(plan.PostGains[i]),
            });
        var o = new JsonObject();
        o["reverb"] = plan.Reverb is { } r
            ? new JsonObject
            {
                ["roomMb"] = r.RoomMb, ["roomHfMb"] = r.RoomHfMb, ["decayMs"] = r.DecayMs, ["decayHfRatioPermille"] = r.DecayHfRatio,
                ["reflectionsMb"] = r.ReflectionsMb, ["reflectionsDelayMs"] = r.ReflectionsDelayMs, ["reverbLevelMb"] = r.ReverbMb,
                ["reverbDelayMs"] = r.ReverbDelayMs, ["diffusionPermille"] = r.Diffusion, ["densityPermille"] = r.Density,
            }
            : "off";
        o["virtualizer"] = plan.Virt is { } v ? new JsonObject { ["mode"] = v.Binaural ? "BINAURAL" : "TRANSAURAL", ["strength"] = v.Strength } : "off";
        o["eqBands"] = bands;
        o["preampDb"] = F(plan.PreampDb);
        o["inputGainsDb"] = Json.Array(plan.InputGainsDb);
        var l = plan.LimiterCfg;
        o["limiter"] = new JsonObject
        {
            ["enabled"] = plan.Limiter, ["attackMs"] = F(l.AttackMs), ["releaseMs"] = F(l.ReleaseMs),
            ["ratio"] = F(l.Ratio), ["thresholdDb"] = F(l.ThresholdDb), ["postGainDb"] = F(l.PostGainDb),
        };
        o["mbc"] = !plan.Mbc.On ? "off" : Json.Array(plan.Mbc.Bands.Select(m => (JsonNode)new JsonObject
        {
            ["enabled"] = m.Enabled, ["upperHz"] = F(m.CutoffHz), ["ratio"] = F(m.Ratio), ["thresholdDb"] = F(m.ThresholdDb),
            ["preGainDb"] = F(m.PreGainDb), ["postGainDb"] = F(m.PostGainDb), ["attackMs"] = F(m.AttackMs), ["releaseMs"] = F(m.ReleaseMs),
        }));
        o["loudnessMb"] = plan.LoudnessMb is { } lm ? lm : "off";
        return o;
    }

    public static JsonObject Ui(Profile p)
    {
        var o = ProfileJson.ToJson(p);
        var c = p.Space.Controls;
        o["sliderPercent"] = new JsonObject
        {
            ["amount"] = p.Space.Amount, ["size"] = (int)(c.Size * 100), ["decay"] = (int)(c.Decay * 100), ["wet"] = (int)(c.Wet * 100),
            ["preDelay"] = (int)(c.PreDelay * 100), ["damping"] = (int)(c.Damping * 100), ["density"] = (int)(c.Density * 100),
            ["virtStrength"] = (int)(p.Space.VirtStrength * 100), ["depth"] = p.Tone.Depth, ["bass"] = p.Tone.Bass, ["loudness"] = p.Tone.Loudness,
        };
        return o;
    }

    public static JsonObject Settings(IReadOnlyDictionary<DeviceClass, Profile> profiles, DeviceClass active)
    {
        var o = new JsonObject { ["activeProfile"] = J.Name(active) };
        foreach (var (c, p) in profiles) o[J.Name(c)] = new JsonObject { ["ui"] = Ui(p), ["mapped"] = Mapped(p) };
        return o;
    }
}

/// <summary>Human readable "UI value -> mapped value" lines between two profiles.</summary>
public static class ChangeDiff
{
    private static void Flatten(string prefix, JsonNode? v, Dictionary<string, string> o)
    {
        switch (v)
        {
            case JsonObject j: foreach (var (k, x) in j) Flatten(prefix.Length == 0 ? k : $"{prefix}.{k}", x, o); break;
            case JsonArray a: for (var i = 0; i < a.Count; i++) Flatten($"{prefix}[{i}]", a[i], o); break;
            default: o[prefix] = Text(v as JsonValue); break;
        }
    }

    private static string Text(JsonValue? v)
    {
        if (v == null) return "null";
        if (v.TryGetValue<string>(out var s)) return s;
        if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
        if (v.TryGetValue<float>(out var f)) return J.Str(f);
        if (v.TryGetValue<double>(out var d)) return J.Str(d);
        return v.ToJsonString();
    }

    public static List<string> Describe(Profile old, Profile now, DeviceClass cls)
    {
        var lines = new List<string>();
        void Diff(string tag, JsonObject a, JsonObject b)
        {
            Dictionary<string, string> fa = [], fb = [];
            Flatten("", a, fa); Flatten("", b, fb);
            foreach (var (k, v) in fb)
                if (!fa.TryGetValue(k, out var was) || was != v) lines.Add($"{tag} {k}: {was ?? "null"} -> {v}");
        }
        Diff("ui", ProfileJson.ToJson(old), ProfileJson.ToJson(now));
        Diff("mapped", DiagJson.Mapped(old), DiagJson.Mapped(now));
        return lines.Select(x => $"[{cls.ToString().ToLowerInvariant()}] {x}").ToList();
    }
}

/// <summary>Builds the shareable diagnostics zip from named texts.</summary>
public static class DiagExport
{
    public static string Build(string folder, IEnumerable<(string Name, string Text)> entries, DateTime? now = null)
    {
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.GetFiles(folder, "tone-diagnostics*")) File.Delete(old);
        var stamp = (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(folder, $"tone-diagnostics-{stamp}.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open());
            w.Write(text);
        }
        return path;
    }
}

/// <summary>Smoothed 0..1 levels: overall RMS and three bands.</summary>
public sealed record VizFrame(float Rms = 0f, float Bass = 0f, float Mid = 0f, float High = 0f, float RmsDb = -120f, float Centroid = 0f);

/// <summary>A raw level reading.</summary>
public sealed record VizSnap(long Ts, double RmsDb, double Centroid);

public static class Viz
{
    private static readonly Queue<VizSnap> Ring = new();

    public static void Push(VizSnap s) { lock (Ring) { if (Ring.Count >= 150) Ring.Dequeue(); Ring.Enqueue(s); } }
    public static void Clear() { lock (Ring) Ring.Clear(); }

    /// <summary>Nearest reading with signal to the given time, within 400 ms.</summary>
    public static VizSnap? SnapshotAt(long ts)
    {
        lock (Ring)
        {
            var s = Ring.Where(x => x.RmsDb > -60).MinBy(x => Math.Abs(x.Ts - ts));
            return s != null && Math.Abs(s.Ts - ts) < 400 ? s : null;
        }
    }

    /// <summary>Average over readings with signal since the given time.</summary>
    public static (double RmsDb, double Centroid, int Count)? AverageSince(long ts)
    {
        lock (Ring)
        {
            var l = Ring.Where(x => x.Ts >= ts && x.RmsDb > -60).ToList();
            return l.Count == 0 ? null : (l.Average(x => x.RmsDb), l.Average(x => x.Centroid), l.Count);
        }
    }

    public static VizFrame Smooth(VizFrame a, VizFrame b)
    {
        static float F(float x, float y) => y > x ? x + (y - x) * .6f : x + (y - x) * .2f;
        return new VizFrame(F(a.Rms, b.Rms), F(a.Bass, b.Bass), F(a.Mid, b.Mid), F(a.High, b.High), b.RmsDb, b.Centroid);
    }

    /// <summary>From an unsigned 8-bit waveform and a packed FFT of signed bytes [DC, Nyquist, re1, im1, ...].</summary>
    public static VizFrame Measure(byte[] wave, sbyte[] fft, int sampleRate)
    {
        var sum = 0.0;
        foreach (var b in wave) { var x = (b - 128) / 128.0; sum += x * x; }
        var rms = (float)Math.Sqrt(sum / wave.Length);
        var bins = fft.Length / 2;
        var hz = sampleRate / 2f / bins;
        double num = 0.0, den = 0.0;
        for (var k = 1; k < bins; k++)
        {
            var m = Math.Sqrt((double)fft[2 * k] * fft[2 * k] + (double)fft[2 * k + 1] * fft[2 * k + 1]);
            num += m * k * hz; den += m;
        }
        var centroid = den < 1e-6 ? 0f : (float)(num / den);
        var rmsDb = (float)(20.0 * Math.Log10(Math.Max(rms, 1e-6)));
        float Band(float lo, float hi)
        {
            var acc = 0f; var n = 0;
            for (var k = 1; k < bins; k++)
            {
                var f = k * hz;
                if (f < lo || f >= hi) continue;
                acc += J.Hypot(fft[2 * k], fft[2 * k + 1]); n++;
            }
            return n == 0 ? 0f : J.Sqrt(Math.Clamp(acc / n / 90f, 0f, 1f));
        }
        return new VizFrame(J.Sqrt(Math.Clamp(rms * 3f, 0f, 1f)), Band(20f, 250f), Band(250f, 2000f), Band(2000f, 10000f), rmsDb, centroid);
    }
}
