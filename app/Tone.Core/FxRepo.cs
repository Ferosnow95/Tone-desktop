using System.Text.Json.Nodes;

namespace Tone.Core;

/// <summary>A LiveProg script for the picker.</summary>
public sealed record ScriptEntry(string Id, string Name, string Blurb, bool Hidden = false, bool User = false, string Group = "");

/// <summary>Storage behind the extra effects: scripts, hearing results and the listening log.</summary>
public sealed class FxRepo
{
    private const string Assets = "Liveprog";
    private const int MaxScript = 512 * 1024;

    private readonly string _folder, _userFolder, _assets;
    private readonly FxStatusStore _status;
    private readonly Func<DateTime> _now;
    private readonly object _lock = new();
    private readonly Dictionary<string, string> _texts = [];
    private DoseLog _log;
    private DateTime _savedAt = DateTime.MinValue;

    /// <summary>Raised when stored data that changes a plan changes.</summary>
    public event Action? Changed;
    public EqMap<string, HearingResult> AllHearing { get; private set; }
    public DoseSnapshot Dose { get; private set; }

    /// <summary>userFolder holds the files the user brings; hearing results and the listening log stay in folder.</summary>
    public FxRepo(string folder, string assets, FxStatusStore? status = null, Func<DateTime>? now = null, string? userFolder = null)
    {
        _folder = folder; _assets = assets; _status = status ?? FxStatus.Shared; _now = now ?? (() => DateTime.Now);
        _userFolder = userFolder ?? folder;
        Directory.CreateDirectory(folder);
        AllHearing = HearingStore.FromJson(ReadStored("hearing.json"));
        _log = DoseLog.FromJson(ReadStored("dose.json"));
        Dose = _log.Snapshot(Today());
    }

    private string? Read(string name) { var f = Path.Combine(_folder, name); return File.Exists(f) ? File.ReadAllText(f) : null; }
    private string? ReadStored(string name) => Store.ReadJson(Path.Combine(_folder, name));
    private void Write(string name, string text) => Store.Write(Path.Combine(_folder, name), text);
    private string UserDir() => Directory.CreateDirectory(Path.Combine(_userFolder, "Liveprog")).FullName;

    public List<ScriptEntry> Scripts()
    {
        var r = EelCatalog.All.Select(x => new ScriptEntry(x.Id, x.Name, x.Blurb, x.Hidden, Group: x.Group)).ToList();
        foreach (var f in new DirectoryInfo(UserDir()).GetFiles().OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            var desc = ScriptText("user:" + f.Name) is { } t ? EelParser.Parse(t).Description : "";
            var name = f.Name.EndsWith(".eel", StringComparison.Ordinal) ? f.Name[..^4] : f.Name;
            r.Add(new ScriptEntry("user:" + f.Name, name, desc, User: true, Group: "My scripts"));
        }
        return r;
    }

    private static string FileName(string id) => Path.GetFileName(id[(id.IndexOf(':') + 1)..]);

    public string? ScriptText(string id)
    {
        if (id.Length == 0) return null;
        lock (_lock) if (_texts.TryGetValue(id, out var t)) return t;
        try
        {
            var path = id.StartsWith("builtin:", StringComparison.Ordinal) ? Path.Combine(_assets, Assets, FileName(id))
                : id.StartsWith("user:", StringComparison.Ordinal) ? Path.Combine(UserDir(), FileName(id)) : null;
            if (path == null) return null;
            var text = File.ReadAllText(path);
            lock (_lock) _texts[id] = text;
            return text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The script's parameters with the chosen values filled in.</summary>
    public List<EelParam> Params(string id, IReadOnlyDictionary<string, float> chosen) =>
        ScriptText(id) is { } t ? EelParser.Parse(t).Params.Select(p => chosen.TryGetValue(p.Key, out var v) ? p with { Value = p.Clamp(v) } : p).ToList() : [];

    /// <summary>Copies a picked .eel file; returns its id, or null when it is not a usable script.</summary>
    public string? ImportScript(string path)
    {
        try
        {
            var name = Path.GetFileName(path);
            if (!name.EndsWith(".eel", StringComparison.OrdinalIgnoreCase) || new FileInfo(path).Length > MaxScript) return null;
            var bytes = File.ReadAllBytes(path);
            var text = System.Text.Encoding.UTF8.GetString(bytes);
            if (bytes.Length > MaxScript || !text.Contains("@init") || !text.Contains("@sample")) return null;
            File.WriteAllBytes(Path.Combine(UserDir(), name), bytes);
            lock (_lock) _texts.Remove("user:" + name);
            _status.Unblock(); Changed?.Invoke();
            return "user:" + name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public void DeleteScript(string id)
    {
        if (!id.StartsWith("user:", StringComparison.Ordinal)) return;
        File.Delete(Path.Combine(UserDir(), FileName(id)));
        lock (_lock) _texts.Remove(id);
        Changed?.Invoke();
    }

    public HearingResult? HearingFor(string key) => AllHearing.TryGetValue(key, out var r) ? r : null;

    /// <summary>Saves (or with null forgets) the result for an output.</summary>
    public void SaveHearing(string key, HearingResult? result)
    {
        lock (_lock)
        {
            AllHearing = result == null ? new(AllHearing.Where(p => p.Key != key)) : AllHearing.With(key, result);
            Write("hearing.json", HearingStore.ToJson(AllHearing));
        }
        Changed?.Invoke();
    }

    private long Today() => DateOnly.FromDateTime(_now()).DayNumber - new DateOnly(1970, 1, 1).DayNumber;

    public DoseSnapshot Record(double seconds, float dba, float reductionDb)
    {
        lock (_lock)
        {
            var day = Today();
            _log.Add(day, seconds, dba);
            Dose = _log.Snapshot(day, dba, reductionDb);
            if ((_now() - _savedAt).TotalMilliseconds > 15_000) SaveDose();
            return Dose;
        }
    }

    public void SaveDose()
    {
        lock (_lock) { _savedAt = _now(); Write("dose.json", _log.ToJson()); }
    }

    /// <summary>80 or 100 the first time that share of the week is passed on a day, else null.</summary>
    public int? Reminder(DoseSnapshot s)
    {
        lock (_lock)
        {
            if (s.WeekPercent < 80f) return null;
            var level = s.WeekPercent >= 100f ? 100 : 80;
            var o = Json.TryParse(Read("reminded.json")) ?? new JsonObject();
            if (o.OptDouble(level.ToString(), -1) == Today()) return null;
            o[level.ToString()] = Today();
            Write("reminded.json", o.ToJsonString());
            return level;
        }
    }

    public void ResetDose()
    {
        lock (_lock)
        {
            _log = new DoseLog(); Dose = _log.Snapshot(Today());
            File.Delete(Path.Combine(_folder, "dose.json")); File.Delete(Path.Combine(_folder, "reminded.json"));
        }
    }
}
