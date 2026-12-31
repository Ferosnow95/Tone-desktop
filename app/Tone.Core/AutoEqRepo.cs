using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace Tone.Core;

/// <summary>An output a profile can be assigned to.</summary>
public sealed record DeviceChoice(string Key, string Name, string Note);

/// <summary>A headphone profile saved for one output.</summary>
public sealed record AutoEqAssign(string Key, string DeviceName, AutoEqProfile Profile);

/// <summary>A DDC saved for one output, same keys as <see cref="AutoEqAssign"/>.</summary>
public sealed record DdcAssign(string Key, string DeviceName, DdcData Data);

internal static class Saved
{
    public static EqMap<string, T> Read<T>(string? s, Func<string, JsonObject, T?> one) where T : class
    {
        if (string.IsNullOrWhiteSpace(s)) return EqMap<string, T>.Empty;
        try
        {
            var r = new List<KeyValuePair<string, T>>();
            foreach (var (k, n) in Json.Parse(s))
                if (one(k, n!.AsObject()) is { } v) r.Add(new(k, v));
            return new(r);
        }
        catch (Exception) { return EqMap<string, T>.Empty; }
    }

    /// <summary>An exact key match first, then a saved device of the same name; headphones only.</summary>
    public static T? Lookup<T>(IReadOnlyDictionary<string, T> m, RouteInfo r, Func<T, string> name) where T : class =>
        r.Cls != DeviceClass.Headphones ? null :
        m.TryGetValue(r.Key, out var v) ? v :
        m.Values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(name(x)) && name(x).Equals(r.Name, StringComparison.OrdinalIgnoreCase));
}

public static class AutoEqStore
{
    public static string ToJson(IReadOnlyDictionary<string, AutoEqAssign> m)
    {
        var o = new JsonObject();
        foreach (var (k, a) in m) o[k] = new JsonObject { ["device"] = a.DeviceName, ["profile"] = ProfileJson.AutoEq(a.Profile) };
        return o.ToJsonString();
    }
    public static EqMap<string, AutoEqAssign> FromJson(string? s) => Saved.Read(s, (k, e) =>
        ProfileJson.AutoEq(e["profile"]!.AsObject()) is { } p ? new AutoEqAssign(k, e.OptString("device"), p) : null);
    public static AutoEqAssign? Lookup(IReadOnlyDictionary<string, AutoEqAssign> m, RouteInfo r) => Saved.Lookup(m, r, a => a.DeviceName);
}

public static class DdcStore
{
    public static string ToJson(IReadOnlyDictionary<string, DdcAssign> m)
    {
        var o = new JsonObject();
        foreach (var (k, a) in m) o[k] = new JsonObject { ["device"] = a.DeviceName, ["ddc"] = ProfileJson.Ddc(a.Data) };
        return o.ToJsonString();
    }
    public static EqMap<string, DdcAssign> FromJson(string? s) => Saved.Read(s, (k, e) =>
        ProfileJson.DdcFromJson(e.OptObject("ddc")) is { } d ? new DdcAssign(k, e.OptString("device"), d) : null);
    public static DdcAssign? Lookup(IReadOnlyDictionary<string, DdcAssign> m, RouteInfo r) => Saved.Lookup(m, r, a => a.DeviceName);
}

internal static class Download
{
    public static async Task<string> Get(HttpClient http, string url)
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("Tone-Windows");
        using var res = await http.SendAsync(req, cancel.Token).ConfigureAwait(false);
        if (res.StatusCode != System.Net.HttpStatusCode.OK) throw new HttpRequestException($"HTTP {(int)res.StatusCode}");
        return await res.Content.ReadAsStringAsync(cancel.Token).ConfigureAwait(false);
    }

    /// <summary>A file name that stays the same between runs.</summary>
    public static string Hash(string s) => s.Aggregate(0, (h, c) => unchecked(31 * h + c)).ToString("x");
}

/// <summary>Downloads the AutoEq index and profiles and keeps them on disk, so the picker works offline afterwards.</summary>
public sealed class AutoEqRepo
{
    private readonly string _dir, _indexFile;
    private readonly HttpClient _http;
    private volatile List<AutoEqEntry>? _memo;

    public AutoEqRepo(string folder, HttpClient http)
    {
        _dir = Path.Combine(folder, "autoeq");
        Directory.CreateDirectory(_dir);
        _indexFile = Path.Combine(_dir, "INDEX.md");
        _http = http;
    }

    public int CachedCount => _memo?.Count ?? 0;
    public bool HasIndex => File.Exists(_indexFile) && new FileInfo(_indexFile).Length > 1000;

    /// <summary>The index; from disk unless refresh or missing. A failed refresh falls back to the cached copy.</summary>
    public async Task<List<AutoEqEntry>> Index(bool refresh = false)
    {
        if (!refresh && _memo is { } m) return m;
        if (!refresh && HasIndex) return _memo = AutoEqParser.ParseIndex(await File.ReadAllTextAsync(_indexFile).ConfigureAwait(false));
        string text;
        try { text = await Download.Get(_http, AutoEqParser.IndexUrl).ConfigureAwait(false); }
        catch (Exception) when (HasIndex) { return _memo = AutoEqParser.ParseIndex(await File.ReadAllTextAsync(_indexFile).ConfigureAwait(false)); }
        var list = AutoEqParser.ParseIndex(text);
        if (list.Count == 0) throw new InvalidDataException("index is empty");
        await File.WriteAllTextAsync(_indexFile, text).ConfigureAwait(false);
        return _memo = list;
    }

    /// <summary>Fetches and parses one profile (ParametricEQ.txt), cached on disk.</summary>
    public async Task<AutoEqProfile> Profile(AutoEqEntry e)
    {
        var f = Path.Combine(_dir, $"p_{Download.Hash(e.RawPath)}.txt");
        string text;
        if (File.Exists(f)) text = await File.ReadAllTextAsync(f).ConfigureAwait(false);
        else
        {
            text = await Download.Get(_http, AutoEqParser.ProfileUrl(e)).ConfigureAwait(false);
            await File.WriteAllTextAsync(f, text).ConfigureAwait(false);
        }
        var p = AutoEqParser.Parse(text) ?? throw new InvalidDataException("no filters in profile");
        return new AutoEqProfile(e.Name, e.Source, e.Path, p.Preamp, p.Filters);
    }
}

public sealed record DdcEntry(string Name, string Repo, string Path)
{
    public string Label => Name;
    public string Sub => Repo.Split('/')[0];
}

public static class DdcIndex
{
    /// <summary>Collections the files come from.</summary>
    public static readonly IReadOnlyDictionary<string, string> Repos = new Dictionary<string, string>
    {
        ["j"] = "jadilson12/Viper4Android-presets", ["p"] = "programminghoch10/ViPER4AndroidRepackaged",
    };

    /// <summary>Lines of "key|path/to/file.vdc" (the bundled list), or "owner/repo|path" once refreshed.</summary>
    public static List<DdcEntry> Parse(string text)
    {
        var r = new List<DdcEntry>();
        foreach (var l in J.Lines(text))
        {
            var i = l.IndexOf('|');
            if (i <= 0) continue;
            var key = l[..i];
            var repo = Repos.TryGetValue(key, out var v) ? v : key.Contains('/') ? key : null;
            var path = l[(i + 1)..].Trim();
            if (repo == null || !path.EndsWith(".vdc", StringComparison.OrdinalIgnoreCase)) continue;
            var name = path[(path.LastIndexOf('/') + 1)..];
            if (name.EndsWith(".vdc", StringComparison.Ordinal)) name = name[..^4];
            if (name.EndsWith(".VDC", StringComparison.Ordinal)) name = name[..^4];
            r.Add(new DdcEntry(name, repo, path));
        }
        return r;
    }

    /// <summary>Paths of every .vdc blob in a GitHub git-trees response.</summary>
    public static List<string> ParseTree(string json)
    {
        try
        {
            return Json.Parse(json)["tree"]!.AsArray().Select(x => x!.AsObject())
                .Where(x => x.OptString("type") == "blob" && x.OptString("path").EndsWith(".vdc", StringComparison.OrdinalIgnoreCase))
                .Select(x => x.OptString("path")).ToList();
        }
        catch (Exception) { return []; }
    }

    public static List<DdcEntry> Search(IReadOnlyList<DdcEntry> all, string q, int limit = int.MaxValue)
    {
        var w = AutoEqParser.Words(q);
        if (w.Length == 0) return all.OrderBy(e => e.Name.ToLowerInvariant(), StringComparer.Ordinal).Take(limit).ToList();
        return all.Where(e => { var h = e.Name.ToLowerInvariant(); return w.All(x => h.Contains(x, StringComparison.Ordinal)); })
            .OrderBy(e => e.Name.Length).Take(limit).ToList();
    }

    public static string Url(DdcEntry e) => $"https://raw.githubusercontent.com/{e.Repo}/HEAD/" + string.Join("/", e.Path.Split('/').Select(Pct.Encode));
}

/// <summary>The DDC list (bundled snapshot, refreshable) and on-demand file downloads, cached on disk.</summary>
public sealed class DdcRepo
{
    private readonly string _dir, _indexFile, _assets;
    private readonly HttpClient _http;
    private volatile List<DdcEntry>? _memo;

    public DdcRepo(string folder, string assets, HttpClient http)
    {
        _dir = Path.Combine(folder, "DDC");
        Directory.CreateDirectory(_dir);
        _indexFile = Path.Combine(_dir, "index.txt");
        _assets = assets;
        _http = http;
    }

    public async Task<List<DdcEntry>> Index(bool refresh = false)
    {
        if (!refresh && _memo is { } m) return m;
        if (refresh)
        {
            var lines = new List<string>();
            var seen = new HashSet<string>();
            foreach (var repo in DdcIndex.Repos.Values)
                foreach (var p in DdcIndex.ParseTree(await Download.Get(_http, $"https://api.github.com/repos/{repo}/git/trees/HEAD?recursive=1").ConfigureAwait(false)))
                    if (seen.Add(p[(p.LastIndexOf('/') + 1)..].ToLowerInvariant())) lines.Add($"{repo}|{p}");
            if (lines.Count == 0) throw new InvalidDataException("no files listed");
            await File.WriteAllTextAsync(_indexFile, string.Join("\n", lines)).ConfigureAwait(false);
        }
        var src = File.Exists(_indexFile) ? _indexFile : Path.Combine(_assets, "ddc_index.txt");
        return _memo = DdcIndex.Parse(await File.ReadAllTextAsync(src).ConfigureAwait(false));
    }

    public async Task<DdcData> Load(DdcEntry e)
    {
        var f = Path.Combine(_dir, $"f_{Download.Hash(e.Repo + e.Path)}.vdc");
        string text;
        if (File.Exists(f)) text = await File.ReadAllTextAsync(f).ConfigureAwait(false);
        else
        {
            text = await Download.Get(_http, DdcIndex.Url(e)).ConfigureAwait(false);
            await File.WriteAllTextAsync(f, text).ConfigureAwait(false);
        }
        return DdcParser.Parse(e.Name, text) ?? throw new InvalidDataException("not a usable .vdc file");
    }
}
