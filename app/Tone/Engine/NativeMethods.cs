using System.Runtime.InteropServices;

namespace Tone.Engine;

/// <summary>P/Invoke bindings for the flat C API in engine/ToneEngine/include/tone.h.</summary>
internal static partial class NativeMethods
{
    private const string Dll = "ToneEngine";

    public const int ToneOk = 0;
    public const int ToneErrNotInitialized = -1;
    public const int ToneErrInitFailed = -2;
    public const int ToneErrInvalidArg = -3;

    [LibraryImport(Dll)]
    public static partial int tone_api_version();

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf8)]
    public static partial string tone_version();

    [LibraryImport(Dll)]
    public static partial int tone_init();

    [LibraryImport(Dll)]
    public static partial void tone_shutdown();

    [LibraryImport(Dll)]
    public static partial int tone_set_power(int on);

    [LibraryImport(Dll)]
    public static partial int tone_get_power(out int on);

    // Effects (index matches DfxDsp::Effect; values 0..10).
    public const int EffectCount = 5;

    [LibraryImport(Dll)]
    public static partial int tone_get_effect(int effect, out float value);

    [LibraryImport(Dll)]
    public static partial int tone_set_effect(int effect, float value);

    // Equalizer.
    [LibraryImport(Dll)]
    public static partial int tone_get_eq_band_count(out int count);

    [LibraryImport(Dll)]
    public static partial int tone_set_eq_band_count(int count);

    [LibraryImport(Dll)]
    public static partial int tone_get_eq_band_frequency(int band, out float hz);

    [LibraryImport(Dll)]
    public static partial int tone_set_eq_band_frequency(int band, float hz);

    [LibraryImport(Dll)]
    public static partial int tone_get_eq_band_frequency_range(int band, out float minHz, out float maxHz);

    [LibraryImport(Dll)]
    public static partial int tone_get_eq_band_gain(int band, out float db);

    [LibraryImport(Dll)]
    public static partial int tone_set_eq_band_gain(int band, float db);

    public const int ToneErrIo = -4;
    public const int ToneErrDsp = -5;

    // Presets (UTF-16 paths and names; preset files are .fac).
    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int tone_load_preset(string path);

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int tone_save_preset(string name, string dir);

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int tone_export_preset(string sourcePath, string name, string dir);

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int tone_import_preset(string file, string presetsDir, [Out] char[]? nameOut, int nameCapacity);

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int tone_get_preset_name(string path, [Out] char[] nameOut, int nameCapacity);
}
