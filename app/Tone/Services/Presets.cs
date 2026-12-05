using Tone.Diagnostics;
using Tone.Engine;

namespace Tone.Services;

public sealed record PresetInfo(string Name, string Path, bool Factory);

/// <summary>FxSound-format (.fac) presets: factory ones shipped with Tone, and the user's own in %APPDATA%\Tone\Presets.</summary>
public static class Presets
{
    public static string FactoryDir => System.IO.Path.Combine(AppContext.BaseDirectory, "Factsoft");
    public static string UserDir { get; } = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tone", "Presets");
    public static string FxSoundDir { get; } = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FxSound", "Presets");
    public static string ExportDir { get; } = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Tone", "Presets");

    public static List<PresetInfo> List()
    {
        var list = new List<PresetInfo>();
        Add(list, FactoryDir, true);
        Add(list, UserDir, false);
        return list.OrderBy(p => p.Factory ? 0 : 1).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static void Add(List<PresetInfo> list, string dir, bool factory)
    {
        if (!Directory.Exists(dir) || !ToneEngine.IsAvailable)
        {
            return;
        }
        foreach (var file in Directory.EnumerateFiles(dir, "*.fac"))
        {
            var name = ToneEngine.GetPresetName(file);
            if (!string.IsNullOrWhiteSpace(name) && list.All(p => p.Name != name))
            {
                list.Add(new PresetInfo(name, file, factory));
            }
        }
    }

    /// <summary>Loads a preset into an output's chain (its own, or the global chain when linked).</summary>
    public static void ApplyTo(PresetInfo preset, string? outputId)
    {
        var p = OutputState.EffectiveProfile(outputId);
        ToneEngine.LoadPreset(preset.Path);
        for (int i = 0; i < ToneEngine.EffectCount; i++)
        {
            float v = ToneEngine.GetEffect(i);
            p.EffectOn[i] = v > 0;
            if (v > 0)
            {
                p.Effects[i] = v;
            }
        }
        p.BandCount = ToneEngine.GetEqBandCount();
        p.EqGains = new float[p.BandCount];
        for (int i = 0; i < p.BandCount; i++)
        {
            p.EqGains[i] = ToneEngine.GetEqBandGain(i);
        }
        p.Curve = "Custom";
        p.Preset = preset.Name;
        OutputState.ProfileEdited(outputId);
        // The engine now holds the preset; put back the playing output's chain (which may be a different one).
        OutputState.ApplyActive();
    }

    /// <summary>Saves an output's chain as a user preset.</summary>
    public static void SaveFrom(string name, string? outputId)
    {
        Directory.CreateDirectory(UserDir);
        var p = OutputState.EffectiveProfile(outputId);
        OutputState.ApplyProfile(p);
        try
        {
            ToneEngine.SavePreset(name, UserDir);
            p.Preset = name;
        }
        finally
        {
            OutputState.ApplyActive();
        }
        Settings.Save();
    }

    public static void Duplicate(PresetInfo preset, string newName)
    {
        Directory.CreateDirectory(UserDir);
        try
        {
            ToneEngine.LoadPreset(preset.Path);
            ToneEngine.SavePreset(newName, UserDir);
        }
        finally
        {
            OutputState.ApplyActive();
        }
    }

    public static string Import(string file)
    {
        Directory.CreateDirectory(UserDir);
        return ToneEngine.ImportPreset(file, UserDir);
    }

    /// <summary>Copies FxSound's own user presets into Tone's folder. Returns how many were copied.</summary>
    public static int ImportFromFxSound()
    {
        if (!Directory.Exists(FxSoundDir))
        {
            return 0;
        }
        int n = 0;
        foreach (var file in Directory.EnumerateFiles(FxSoundDir, "*.fac"))
        {
            try
            {
                Import(file);
                n++;
            }
            catch (Exception ex)
            {
                Log.Error("Import FxSound preset " + file, ex);
            }
        }
        return n;
    }

    public static string Export(PresetInfo preset)
    {
        Directory.CreateDirectory(ExportDir);
        ToneEngine.ExportPreset(preset.Path, preset.Name, ExportDir);
        return ExportDir;
    }

    public static void Delete(PresetInfo preset)
    {
        if (!preset.Factory && File.Exists(preset.Path))
        {
            File.Delete(preset.Path);
        }
    }

    /// <summary>Which outputs use a preset (by name), for the list's "Used by" column.</summary>
    public static string UsedBy(string name)
    {
        var users = OutputState.Outputs.Where(o => OutputState.EffectiveProfile(o.Id).Preset == name).Select(OutputState.ShortName).ToList();
        return users.Count == 0 ? "" : string.Join(", ", users);
    }
}
