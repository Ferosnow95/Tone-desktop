using System.Text.Json;
using System.Text.Json.Serialization;
using Tone.Diagnostics;

namespace Tone.Services;

/// <summary>Effect chain settings for one output, or the global chain.</summary>
public sealed class OutputProfile
{
    /// <summary>When true this output uses the global chain.</summary>
    public bool LinkGlobal { get; set; } = true;
    public float[] Effects { get; set; } = [5f, 3f, 3f, 3f, 5f];
    public bool[] EffectOn { get; set; } = [false, false, false, false, false];
    public int BandCount { get; set; } = 10;
    public float[] EqGains { get; set; } = new float[10];
    public string Curve { get; set; } = "Flat";
    public string? Preset { get; set; }
    public float Balance { get; set; }
    public bool AutoEqOn { get; set; }
    public string? AutoEqName { get; set; }
    /// <summary>AutoEQ correction in dB at <see cref="Eq.IsoBands31"/>.</summary>
    public float[]? AutoEqCorrection { get; set; }

    /// <summary>Preamp applied with AutoEQ (dB, &lt;= 0), through the output gain.</summary>
    public float AutoEqPreamp { get; set; }

    /// <summary>Equalizer depth: scales the user's EQ curve (0 to 2, 1 = as drawn).</summary>
    public float EqDepth { get; set; } = 1f;

    /// <summary>Tone's own effects after the FxSound chain: Reverb, Crossfeed, Spatial, Compressor, Limiter.</summary>
    public bool[] PostOn { get; set; } = [false, false, false, false, true];
    public float[][] PostParams { get; set; } = PostDefaults();

    public static float[][] PostDefaults() =>
    [
        [0.25f, 0.5f, 0.5f],
        [0.5f],
        [0.5f],
        [-18f, 3f, 10f, 150f, 3f],
        [-1f, 80f],
    ];

    public OutputProfile Clone()
    {
        var c = (OutputProfile)MemberwiseClone();
        c.Effects = (float[])Effects.Clone();
        c.EffectOn = (bool[])EffectOn.Clone();
        c.EqGains = (float[])EqGains.Clone();
        c.AutoEqCorrection = (float[]?)AutoEqCorrection?.Clone();
        c.PostOn = (bool[])PostOn.Clone();
        c.PostParams = PostParams.Select(a => (float[])a.Clone()).ToArray();
        return c;
    }
}

public sealed class HotkeySettings
{
    public string TogglePower { get; set; } = "Ctrl+Alt+P";
    public string NextOutput { get; set; } = "Ctrl+Alt+O";
    public string NextMode { get; set; } = "Ctrl+Alt+M";
    public string OpenTone { get; set; } = "Ctrl+Alt+T";
}

public sealed class AppSettings
{
    public bool Power { get; set; } = true;
    public OutputProfile Global { get; set; } = new() { LinkGlobal = false };
    public Dictionary<string, OutputProfile> Outputs { get; set; } = [];
    public string Mode { get; set; } = "Music";

    // Devices and failover
    public bool Failover { get; set; } = true;
    public bool PrioritizeNew { get; set; }

    // General
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool AlwaysOnTop { get; set; }
    public bool Notifications { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;
    public bool HandheldLayout { get; set; }

    // Monitor
    public bool AutoHeadroom { get; set; } = true;
    public float LimiterCeiling { get; set; } = -1f;
    public int LearningSpeed { get; set; } = 1;

    public HotkeySettings Hotkeys { get; set; } = new();
    public bool HotkeysEnabled { get; set; } = true;
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

public static class Settings
{
    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tone");
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public static AppSettings Current { get; private set; } = Load();

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Load settings", ex);
        }
        return new AppSettings();
    }

    public static void Reset()
    {
        Current = new AppSettings();
        Save();
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, SettingsJsonContext.Default.AppSettings));
        }
        catch (Exception ex)
        {
            Log.Error("Save settings", ex);
        }
    }
}
