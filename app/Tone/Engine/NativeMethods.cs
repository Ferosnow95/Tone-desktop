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

    [LibraryImport(Dll)]
    public static partial int tone_get_master_gain(out float db);

    [LibraryImport(Dll)]
    public static partial int tone_set_master_gain(float db);

    [LibraryImport(Dll)]
    public static partial int tone_set_balance(float db);

    [LibraryImport(Dll)]
    public static partial int tone_set_filter_q(float multiplier);

    public const int PostCount = 5;

    [LibraryImport(Dll)]
    public static unsafe partial int tone_set_post_effect(int effect, int enabled, float* parameters, int count);

    [StructLayout(LayoutKind.Sequential)]
    public struct ToneMeters
    {
        public float PeakLeft;
        public float PeakRight;
        public float TruePeakDb;
        public float LufsMomentary;
        public float LufsShort;
        public int ClippedSamples;
        public float GainReductionDb;
    }

    [LibraryImport(Dll)]
    public static partial int tone_get_meters(out ToneMeters meters);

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

    public const int ToneErrNoDevice = -6;
    public const int ToneErrExcluded = -7;

    public const int DeviceId = 0;
    public const int DeviceName = 1;
    public const int DeviceFormFactor = 2;

    public const int DeviceConnected = 1;
    public const int DeviceDefault = 2;
    public const int DeviceOutput = 4;
    public const int DeviceExcluded = 8;

    // Devices (priority order, index 0 = highest).
    [LibraryImport(Dll)]
    public static partial int tone_refresh_devices(out int count);

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int tone_get_device_text(int index, int field, [Out] char[] buffer, int capacity);

    [LibraryImport(Dll)]
    public static partial int tone_get_device_flags(int index, out int flags);

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int tone_set_output(string deviceId);

    [LibraryImport(Dll)]
    public static partial int tone_select_preferred_output();

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int tone_set_device_excluded(string deviceId, int excluded);

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int tone_set_device_priority(string deviceId, int newIndex);

    [LibraryImport(Dll)]
    public static partial int tone_set_prioritize_new_devices(int enabled);

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int tone_forget_device(string deviceId);

    public const int SpectrumBands = 10;

    // Fills up to `count` band levels (0..1 range); returns how many were written.
    [LibraryImport(Dll)]
    public static unsafe partial int tone_get_spectrum(float* values, int count, out int written);
}
