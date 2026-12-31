using Tone.Core;
using Tone.Diagnostics;

namespace Tone.Services;

/// <summary>A profile saved as a .tone.json file: factory ones ship with Tone, the user's are in %APPDATA%\Tone\Presets.</summary>
public sealed record PresetInfo(string Name, string Path, bool Factory);

public static class Presets
{
    public static string FactoryDir { get; } = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Presets");
    public static string UserDir { get; } = System.IO.Path.Combine(SessionHost.UserFolder, "Presets");
    public static string ExportDir { get; } = System.IO.Path.Combine(
        Settings.DemoFolder ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Tone"), "Presets" + (App.Demo ? " export" : ""));

    public static List<PresetInfo> List()
    {
        var list = new List<PresetInfo>();
        Add(list, UserDir, false);
        Add(list, FactoryDir, true);
        return list;
    }

    private static void Add(List<PresetInfo> list, string dir, bool factory)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }
        var found = new List<PresetInfo>();
        foreach (var file in Directory.EnumerateFiles(dir, "*" + PresetFile.Extension))
        {
            var leaf = System.IO.Path.GetFileName(file);
            found.Add(new PresetInfo(leaf[..^PresetFile.Extension.Length], file, factory));
        }
        list.AddRange(found.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase));
    }

    private static (string? Name, Profile Profile) Read(string path) =>
        new FileInfo(path).Length <= PresetFile.MaxBytes && PresetFile.Read(File.ReadAllText(path)) is { } p
            ? p
            : throw new InvalidDataException("That preset could not be read.");

    /// <summary>
    /// Applies a preset to what is shown (the output's own settings, or Global while it is linked), with Undo.
    /// Ear safety stays as it is: no preset may switch it off.
    /// </summary>
    public static void Apply(PresetInfo preset)
    {
        var saved = Read(preset.Path).Profile;
        var (key, before, name) = (Key, Live.Profile, InUse());
        Live.Edit(p => Kept(saved, p));
        Remember(preset.Name);
        App.Main?.Notice("Preset applied", () =>
        {
            // another output's settings are not to be overwritten with these
            if (Key == key)
            {
                Live.Edit(_ => before);
                Remember(name);
            }
        });
    }

    private static Profile Kept(Profile saved, Profile now) => saved with { Fx = saved.Fx with { EarSafety = now.Fx.EarSafety } };

    public static void ApplyStyle(EffectStyle style) => Live.Edit(p => style.Apply(p) with { Style = style.Id });

    private static string Key => Live.Linked ? "Global" : Live.Route.Key;

    private static void Remember(string? name)
    {
        if (name == null)
        {
            Settings.Current.PresetByOutput.Remove(Key);
        }
        else
        {
            Settings.Current.PresetByOutput[Key] = name;
        }
        Settings.Save();
    }

    /// <summary>The preset last applied to what is shown, or null.</summary>
    public static string? InUse(string routeKey) => Settings.Current.PresetByOutput.GetValueOrDefault(routeKey == Live.Route.Key ? Key : routeKey);

    private static string? InUse() => InUse(Live.Route.Key);

    // the file of the preset in use, read once per change to it
    private static (string Path, DateTime At, Profile Profile)? s_read;

    /// <summary>What the preset button reads: the name, "name, edited" once something changed, or "No preset".</summary>
    public static string Label()
    {
        if (InUse() is not { } name || List().FirstOrDefault(p => p.Name == name) is not { } preset)
        {
            return "No preset";
        }
        try
        {
            var at = File.GetLastWriteTimeUtc(preset.Path);
            if (s_read is not { } r || r.Path != preset.Path || r.At != at)
            {
                s_read = (preset.Path, at, Read(preset.Path).Profile);
            }
            var now = Live.Profile;
            var same = ProfileJson.ToJson(Kept(s_read.Value.Profile, now)).ToJsonString() == ProfileJson.ToJson(now).ToJsonString();
            return same ? name : name + ", edited";
        }
        catch (Exception ex)
        {
            Log.Failure("Read the preset in use", ex);
            return name;
        }
    }

    /// <summary>Writes a user preset under a name that is still free and returns that name.</summary>
    private static string Add(string name, Profile p)
    {
        Directory.CreateDirectory(UserDir);
        var stem = PresetFile.Clean(name);
        if (stem.Length == 0)
        {
            stem = "Preset";
        }
        var free = stem;
        for (var n = 2; List().Any(x => x.Name.Equals(free, StringComparison.OrdinalIgnoreCase)); n++)
        {
            free = $"{stem} {n}";
        }
        Core.Store.Write(System.IO.Path.Combine(UserDir, free + PresetFile.Extension), PresetFile.Write(free, p));
        return free;
    }

    public static string SaveFrom(string name)
    {
        var saved = Add(name, Live.Profile);
        Remember(saved);
        return saved;
    }

    public static string Rename(PresetInfo preset, string name)
    {
        var stem = PresetFile.Clean(name);
        if (preset.Factory || stem.Length == 0 || stem == preset.Name)
        {
            return preset.Name;
        }
        var profile = Read(preset.Path).Profile;
        // a change of capitals only would find its own file taken
        if (stem.Equals(preset.Name, StringComparison.OrdinalIgnoreCase))
        {
            var path = System.IO.Path.Combine(UserDir, stem + PresetFile.Extension);
            File.Move(preset.Path, path);
            Core.Store.Write(path, PresetFile.Write(stem, profile));
        }
        else
        {
            stem = Add(stem, profile);
            File.Delete(preset.Path);
        }
        Forget(preset.Name, stem);
        return stem;
    }

    private static void Forget(string name, string? now)
    {
        foreach (var key in Settings.Current.PresetByOutput.Where(x => x.Value == name).Select(x => x.Key).ToList())
        {
            if (now == null)
            {
                Settings.Current.PresetByOutput.Remove(key);
            }
            else
            {
                Settings.Current.PresetByOutput[key] = now;
            }
        }
        Settings.Save();
    }

    /// <summary>Imports a .tone.json profile or a .fac preset and says what came over.</summary>
    public static string Import(string file)
    {
        if (new FileInfo(file).Length > PresetFile.MaxBytes)
        {
            throw new InvalidDataException("That file is not a preset.");
        }
        var text = File.ReadAllText(file);
        var stem = System.IO.Path.GetFileName(file);
        stem = stem.EndsWith(PresetFile.Extension, StringComparison.OrdinalIgnoreCase)
            ? stem[..^PresetFile.Extension.Length]
            : System.IO.Path.GetFileNameWithoutExtension(stem);
        if (file.EndsWith(".fac", StringComparison.OrdinalIgnoreCase))
        {
            var fac = PresetFile.FromFac(text, stem) ?? throw new InvalidDataException("That file is not an FxSound preset.");
            return $"Imported {Add(fac.Name, fac.Profile)}: the EQ only. FxSound's effects were dropped.";
        }
        var p = PresetFile.Read(text) ?? throw new InvalidDataException("That file is not a Tone profile.");
        return "Imported " + Add(p.Name ?? stem, p.Profile);
    }

    public static string Export(PresetInfo preset)
    {
        Directory.CreateDirectory(ExportDir);
        File.Copy(preset.Path, System.IO.Path.Combine(ExportDir, preset.Name + PresetFile.Extension), true);
        return ExportDir;
    }

    public static void Delete(PresetInfo preset)
    {
        if (!preset.Factory && File.Exists(preset.Path))
        {
            File.Delete(preset.Path);
            Forget(preset.Name, null);
        }
    }

    /// <summary>Applies the preset after the one in use (hotkey).</summary>
    public static void Next()
    {
        try
        {
            var all = List();
            if (all.Count == 0)
            {
                return;
            }
            var i = all.FindIndex(p => p.Name == InUse(Live.Route.Key));
            Apply(all[(i + 1) % all.Count]);
        }
        catch (Exception ex)
        {
            Log.Failure("Next preset", ex);
        }
    }

    /// <summary>The master switches of the tray panel, its menu and the Game Bar widget: as on the phone, Tone covers Dynamics.</summary>
    public static readonly string[] Masters = ["Tone and Dynamics", "Space"];

    public static bool MasterOn(Profile p, int i) => i == 0 ? p.Switches.Tone : p.Switches.Space;

    public static Profile MasterSet(Profile p, int i, bool on) => p.With(i == 0 ? Toggle.Tone : Toggle.Space, on);
}
