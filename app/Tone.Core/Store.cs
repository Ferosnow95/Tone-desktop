using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tone.Core;

/// <summary>Files that must never be left half written.</summary>
public static class Store
{
    /// <summary>Writes a temporary file beside the target and moves it over it.</summary>
    public static void Write(string path, string text)
    {
        var temp = path + ".tmp";
        using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write))
        {
            f.Write(Encoding.UTF8.GetBytes(text));
            f.Flush(true);
        }
        // Windows refuses to replace a file while anything else has it open, a virus scanner for one
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temp, path, true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 40)
            {
                Thread.Sleep(25);
            }
        }
    }

    /// <summary>The text of a JSON object file; null when it is missing. A broken one is renamed to .bad and reads as missing.</summary>
    public static string? ReadJson(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path);
            try { if (JsonNode.Parse(text) is JsonObject) return text; }
            catch (JsonException) { }
            File.Move(path, path + ".bad", true);
            ReassertLog.Add("storage", null, null, $"{Path.GetFileName(path)} could not be read and was set aside", "defaults are used");
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ReassertLog.Add("storage", null, null, $"{Path.GetFileName(path)} could not be opened", e.Message);
            return null;
        }
    }
}

/// <summary>
/// Settings per output: the phone app's settings JSON, one file per output plus Global, with what the output borrows
/// from Global and what it counts as beside it. AutoEQ and DDC assignments are kept per output as on the phone.
/// </summary>
public sealed class ProfileStore
{
    private const string Global = "Global";
    private readonly string _dir, _userFolder;
    private readonly object _lock = new();

    /// <summary>Raised when anything that changes a plan changes.</summary>
    public event Action? Changed;

    public ProfileStore(string dataFolder, string userFolder)
    {
        _dir = Directory.CreateDirectory(Path.Combine(dataFolder, "profiles")).FullName;
        _userFolder = userFolder;
    }

    /// <summary>A name that Windows accepts, with a hash of the key so that two keys never share a file.</summary>
    private static string FileName(string key)
    {
        var hash = 2166136261u;
        foreach (var c in key) hash = unchecked((hash ^ c) * 16777619u);
        var safe = new string(key.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_').Take(60).ToArray());
        return $"{safe}-{hash:x8}.json";
    }

    private string PathOf(string? key) => Path.Combine(_dir, key == null ? Global + ".json" : FileName(key));

    /// <summary>Where settings brought over from 0.2 wait: that version knew an output by its endpoint id alone.</summary>
    public static string OldKey(string endpointId) => "legacy:" + endpointId.ToLowerInvariant();

    private static string? OldKeyOf(string key) =>
        key.IndexOf(':') is var i and >= 0 && !key.StartsWith("legacy:") && i + 1 < key.Length ? OldKey(key[(i + 1)..]) : null;

    private JsonObject? Read(string? key)
    {
        if (Store.ReadJson(PathOf(key)) is { } t) return Json.Parse(t);
        return key != null && OldKeyOf(key) is { } old && Store.ReadJson(PathOf(old)) is { } o ? Json.Parse(o) : null;
    }

    public static Profile Default(DeviceClass cls) => WindowsStart.Profile;

    public bool HasFile(string? key) => File.Exists(PathOf(key));

    /// <summary>Writes a migrated profile: Global when the key is null, else an output's own.</summary>
    public void Import(string? key, Profile p, DeviceClass? cls)
    {
        lock (_lock)
        {
            var o = ProfileJson.ToStored(p);
            if (key != null) o["linkGlobal"] = false;
            if (cls is { } c) o["deviceClass"] = c.ToString().ToLowerInvariant();
            Store.Write(PathOf(key), o.ToJsonString());
        }
    }

    public bool Linked(string key)
    {
        lock (_lock) return Read(key)?.OptBoolean("linkGlobal", true) ?? true;
    }

    /// <summary>The profile that runs on an output.</summary>
    public Profile Load(string key, DeviceClass cls)
    {
        lock (_lock)
        {
            var own = Read(key);
            var o = own != null && !own.OptBoolean("linkGlobal", true) ? own : Read(null);
            return o == null ? Default(cls) : ProfileJson.FromStored(o);
        }
    }

    /// <summary>Saves an edit: to Global while the output is linked to it, else to the output's own file.</summary>
    public void Save(string key, Profile p)
    {
        lock (_lock)
        {
            var own = Read(key);
            var linked = own?.OptBoolean("linkGlobal", true) ?? true;
            var o = ProfileJson.ToStored(p);
            if (!linked)
            {
                o["linkGlobal"] = false;
                if (own!["deviceClass"] is { } c) o["deviceClass"] = c.DeepClone();
            }
            Store.Write(PathOf(linked ? null : key), o.ToJsonString());
        }
        Changed?.Invoke();
    }

    /// <summary>Unlinking starts from what was running; linking keeps the output's own settings for later.</summary>
    public void SetLinked(string key, bool linked, DeviceClass cls)
    {
        lock (_lock)
        {
            var o = Read(key);
            if (o == null || !o.ContainsKey("gains"))
            {
                var kept = o?["deviceClass"]?.DeepClone();
                o = ProfileJson.ToStored(Load(key, cls));
                if (kept != null) o["deviceClass"] = kept;
            }
            o["linkGlobal"] = linked;
            Store.Write(PathOf(key), o.ToJsonString());
        }
        Changed?.Invoke();
    }

    /// <summary>What the user says the output is, null to go by what Windows says.</summary>
    public DeviceClass? ClassOverride(string key)
    {
        lock (_lock)
            return Read(key)?.OptString("deviceClass") switch { "headphones" => DeviceClass.Headphones, "speaker" => DeviceClass.Speaker, _ => null };
    }

    public void SetClassOverride(string key, DeviceClass? cls)
    {
        lock (_lock)
        {
            var o = Read(key) ?? new JsonObject { ["linkGlobal"] = true };
            if (cls is { } c) o["deviceClass"] = c.ToString().ToLowerInvariant();
            else o.Remove("deviceClass");
            Store.Write(PathOf(key), o.ToJsonString());
        }
        Changed?.Invoke();
    }

    /// <summary>Drops an output's own settings and corrections.</summary>
    public void Forget(string key)
    {
        lock (_lock)
        {
            File.Delete(PathOf(key));
            if (OldKeyOf(key) is { } old) File.Delete(PathOf(old));
        }
        SaveAutoEq(key, "", null);
        SaveDdc(key, "", null);
    }

    /// <summary>Every output goes back to the defaults; assigned corrections stay.</summary>
    public void Reset()
    {
        lock (_lock)
            foreach (var f in Directory.GetFiles(_dir, "*.json"))
                if (Path.GetFileName(f) is not ("autoeq.json" or "ddc.json")) File.Delete(f);
        Changed?.Invoke();
    }

    private string Assigned(string name) => Path.Combine(_dir, name);

    public AutoEqAssign? AutoEqFor(RouteInfo route)
    {
        lock (_lock)
        {
            var all = AutoEqStore.FromJson(Store.ReadJson(Assigned("autoeq.json")));
            return AutoEqStore.Lookup(all, route) ??
                (route.Cls == DeviceClass.Headphones && OldKeyOf(route.Key) is { } old && all.TryGetValue(old, out var a) ? a : null);
        }
    }

    public DdcAssign? DdcFor(RouteInfo route)
    {
        lock (_lock) return DdcStore.Lookup(DdcStore.FromJson(Store.ReadJson(Assigned("ddc.json"))), route);
    }

    public void SaveAutoEq(string key, string deviceName, AutoEqProfile? profile)
    {
        lock (_lock)
        {
            var all = AutoEqStore.FromJson(Store.ReadJson(Assigned("autoeq.json")));
            var next = profile == null ? new EqMap<string, AutoEqAssign>(all.Where(p => p.Key != key && p.Key != OldKeyOf(key))) : all.With(key, new AutoEqAssign(key, deviceName, profile));
            Store.Write(Assigned("autoeq.json"), AutoEqStore.ToJson(next));
        }
        Changed?.Invoke();
    }

    public void SaveDdc(string key, string deviceName, DdcData? data)
    {
        lock (_lock)
        {
            var all = DdcStore.FromJson(Store.ReadJson(Assigned("ddc.json")));
            var next = data == null ? new EqMap<string, DdcAssign>(all.Where(p => p.Key != key)) : all.With(key, new DdcAssign(key, deviceName, data));
            Store.Write(Assigned("ddc.json"), DdcStore.ToJson(next));
        }
        Changed?.Invoke();
    }

    /// <summary>Reads a picked .vdc and keeps a copy with the user's files; null when it is not usable.</summary>
    public DdcData? ImportDdc(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 1 << 20) return null;
            var text = File.ReadAllText(path);
            var data = DdcParser.Parse(Path.GetFileNameWithoutExtension(path), text);
            if (data == null) return null;
            var dir = Directory.CreateDirectory(Path.Combine(_userFolder, "DDC")).FullName;
            Store.Write(Path.Combine(dir, Path.GetFileName(path)), text);
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
