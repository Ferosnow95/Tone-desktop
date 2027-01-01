using System.Text.Json;
using System.Text.Json.Serialization;
using Tone.Diagnostics;

namespace Tone.Services;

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
    /// <summary>The preset last applied to each output, by route key.</summary>
    public Dictionary<string, string> PresetByOutput { get; set; } = [];
    /// <summary>The visualizer preview in Settings.</summary>
    public bool Visualizer { get; set; } = true;

    // Devices and failover
    public bool Failover { get; set; } = true;
    public bool PrioritizeNew { get; set; }
    /// <summary>The output the user chose last.</summary>
    public string? ChosenOutput { get; set; }
    /// <summary>Endpoint ids in priority order, disabled and unplugged ones included.</summary>
    public List<string> OutputOrder { get; set; } = [];
    public List<string> InputOrder { get; set; } = [];

    // General
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool AlwaysOnTop { get; set; }
    public bool Notifications { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;

    public HotkeySettings Hotkeys { get; set; } = new();
    public bool HotkeysEnabled { get; set; } = true;
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

public static class Settings
{
    /// <summary>With --demo everything is written under one throwaway folder (TONE_DEMO_DIR to choose it); else null.</summary>
    public static string? DemoFolder { get; } = App.Demo
        ? Environment.GetEnvironmentVariable("TONE_DEMO_DIR") ?? Path.Combine(Path.GetTempPath(), "tone-demo-" + Environment.ProcessId)
        : null;

    public static string Folder { get; } = DemoFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tone");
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
            Log.Failure("Saving the app settings", ex);
        }
    }
}
