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
        Add(list, FactoryDir, true);
        Add(list, UserDir, false);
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

    /// <summary>Applies a preset to the selected output. Ear safety stays as it is: no preset may switch it off.</summary>
    public static void Apply(PresetInfo preset)
    {
        var saved = Read(preset.Path).Profile;
        Live.Edit(p => saved with { Fx = saved.Fx with { EarSafety = p.Fx.EarSafety } });
        Remember(preset.Name);
    }

    public static void ApplyStyle(EffectStyle style) => Live.Edit(p => style.Apply(p) with { Style = style.Id });

    private static void Remember(string name)
    {
        Settings.Current.PresetByOutput[Live.Route.Key] = name;
        Settings.Save();
    }

    /// <summary>The preset last applied to an output, or null.</summary>
    public static string? InUse(string routeKey) => Settings.Current.PresetByOutput.GetValueOrDefault(routeKey);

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

    public static void Duplicate(PresetInfo preset) => Add(preset.Name + " copy", Read(preset.Path).Profile);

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

    /// <summary>The master switches of the tray panel, its menu and the Game Bar widget.</summary>
    public static readonly string[] Masters = ["Tone", "Space", "Dynamics"];

    public static bool MasterOn(Profile p, int i) => i switch { 0 => p.Switches.Tone, 1 => p.Switches.Space, _ => CardState.IsOn("comp", p) && p.Switches.Tone };

    public static Profile MasterSet(Profile p, int i, bool on) => i switch
    {
        0 => p.With(Toggle.Tone, on),
        1 => p.With(Toggle.Space, on),
        // the compressor runs under the Tone master
        _ => CardState.Set("comp", on ? p.With(Toggle.Tone, true) : p, on),
    };
}
