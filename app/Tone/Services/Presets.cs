using Tone.Core;
using Tone.Diagnostics;

namespace Tone.Services;

/// <summary>A factory preset is one of the one-tap styles; the user's own are whole profiles saved as JSON.</summary>
public sealed record PresetInfo(string Name, string? Path, EffectStyle? Style)
{
    public bool Factory => Style != null;
}

public static class Presets
{
    private const string Ext = ".tonepreset";

    public static string UserDir { get; } = System.IO.Path.Combine(SessionHost.UserFolder, "Presets");
    public static string ExportDir { get; } = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Tone", "Presets");

    public static List<PresetInfo> List()
    {
        var list = EffectStyle.All.Select(s => new PresetInfo(s.Label, null, s)).ToList();
        if (Directory.Exists(UserDir))
        {
            list.AddRange(Directory.EnumerateFiles(UserDir, "*" + Ext)
                .Select(f => new PresetInfo(System.IO.Path.GetFileNameWithoutExtension(f), f, null))
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase));
        }
        return list;
    }

    private static Profile? Read(string path) =>
        Store.ReadJson(path) is { } t && Json.TryParse(t) is { } o ? ProfileJson.FromJson(o) : null;

    /// <summary>Applies a preset to the selected output.</summary>
    public static void Apply(PresetInfo preset)
    {
        if (preset.Style is { } style)
        {
            Live.Edit(p => style.Apply(p) with { Style = style.Id });
        }
        else if (preset.Path is { } path && Read(path) is { } saved)
        {
            Live.Edit(_ => saved);
        }
        else
        {
            throw new InvalidDataException("That preset could not be read.");
        }
        Settings.Current.PresetByOutput[Live.Route.Key] = preset.Name;
        Settings.Save();
    }

    /// <summary>The preset last applied to an output, or null.</summary>
    public static string? InUse(string routeKey) => Settings.Current.PresetByOutput.GetValueOrDefault(routeKey);

    public static void SaveFrom(string name)
    {
        Directory.CreateDirectory(UserDir);
        Store.Write(System.IO.Path.Combine(UserDir, Clean(name) + Ext), ProfileJson.ToJson(Live.Profile).ToJsonString());
    }

    public static void Duplicate(PresetInfo preset, string newName)
    {
        var p = preset.Style is { } s ? s.Apply(new Profile()) with { Style = s.Id } : Read(preset.Path!);
        if (p == null)
        {
            return;
        }
        Directory.CreateDirectory(UserDir);
        Store.Write(System.IO.Path.Combine(UserDir, Clean(newName) + Ext), ProfileJson.ToJson(p).ToJsonString());
    }

    public static string Clean(string name) => string.Concat(name.Trim().Split(System.IO.Path.GetInvalidFileNameChars()));

    public static string Import(string file)
    {
        if (new FileInfo(file).Length > 1 << 20 || Json.TryParse(File.ReadAllText(file)) == null)
        {
            throw new InvalidDataException("That file is not a preset.");
        }
        Directory.CreateDirectory(UserDir);
        var name = System.IO.Path.GetFileNameWithoutExtension(file);
        File.Copy(file, System.IO.Path.Combine(UserDir, name + Ext), true);
        return name;
    }

    public static string Export(PresetInfo preset)
    {
        Directory.CreateDirectory(ExportDir);
        if (preset.Path is { } path)
        {
            File.Copy(path, System.IO.Path.Combine(ExportDir, preset.Name + Ext), true);
        }
        return ExportDir;
    }

    public static void Delete(PresetInfo preset)
    {
        if (preset.Path is { } path && File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>Applies the preset after the one in use (hotkey).</summary>
    public static void Next()
    {
        try
        {
            var all = List();
            var i = all.FindIndex(p => p.Name == InUse(Live.Route.Key));
            Apply(all[(i + 1) % all.Count]);
        }
        catch (Exception ex)
        {
            Log.Error("Next preset", ex);
        }
    }

    /// <summary>The five quick switches of the tray panel and the Game Bar widget.</summary>
    public static readonly (string Name, Toggle Toggle)[] Quick =
        [("Bass", Toggle.Bass), ("Loudness", Toggle.Loudness), ("Virtual", Toggle.Virtualizer), ("Reverb", Toggle.Reverb), ("Comp", Toggle.Comp)];

    private static string? Card(Toggle t) => t switch { Toggle.Bass => "bass", Toggle.Loudness => "loudness", Toggle.Comp => "comp", _ => null };

    public static bool QuickOn(Profile p, int i) => Card(Quick[i].Toggle) is { } card ? CardState.IsOn(card, p) : p.IsOn(Quick[i].Toggle);

    public static Profile QuickSet(Profile p, int i, bool on) => Card(Quick[i].Toggle) is { } card ? CardState.Set(card, p, on) : p.With(Quick[i].Toggle, on);
}
