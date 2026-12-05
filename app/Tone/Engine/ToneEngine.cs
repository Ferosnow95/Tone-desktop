namespace Tone.Engine;

public sealed class ToneEngineException(string operation, int code)
    : Exception($"{operation} failed ({Describe(code)})")
{
    public int Code { get; } = code;

    private static string Describe(int code) => code switch
    {
        NativeMethods.ToneErrNotInitialized => "engine not initialised",
        NativeMethods.ToneErrInitFailed => "audio system could not be initialised",
        NativeMethods.ToneErrInvalidArg => "invalid argument",
        NativeMethods.ToneErrIo => "file error",
        NativeMethods.ToneErrDsp => "DSP error",
        NativeMethods.ToneErrNoDevice => "device not available",
        NativeMethods.ToneErrExcluded => "device is excluded",
        _ => $"code {code}",
    };
}

public sealed record DeviceInfo(string Id, string Name, string FormFactor, int Flags)
{
    public bool IsConnected => (Flags & NativeMethods.DeviceConnected) != 0;
    public bool IsOutput => (Flags & NativeMethods.DeviceOutput) != 0;
    public bool IsDefault => (Flags & NativeMethods.DeviceDefault) != 0;
    public bool IsExcluded => (Flags & NativeMethods.DeviceExcluded) != 0;

    public override string ToString() => Name;
}

/// <summary>
/// Managed wrapper over the native engine. If ToneEngine.dll is missing or cannot start,
/// <see cref="IsAvailable"/> is false and <see cref="UnavailableReason"/> says why; the app keeps running.
/// </summary>
public static class ToneEngine
{
    public const int EffectCount = NativeMethods.EffectCount;
    public const int SpectrumBands = NativeMethods.SpectrumBands;

    public static bool IsAvailable { get; private set; }
    public static string? UnavailableReason { get; private set; } = "The engine has not been started.";

    public static void Initialize()
    {
        if (IsAvailable)
        {
            return;
        }
        try
        {
            int code = NativeMethods.tone_init();
            if (code != NativeMethods.ToneOk)
            {
                IsAvailable = false;
                UnavailableReason = code == NativeMethods.ToneErrInitFailed
                    ? "The FxSound audio driver was not found or the audio system could not start."
                    : new ToneEngineException("Engine start", code).Message;
                return;
            }
            if (failedByWatchdog)
            {
                // The start finished after the watchdog gave up; keep the reported state consistent.
                NativeMethods.tone_shutdown();
                return;
            }
            IsAvailable = true;
            UnavailableReason = null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            IsAvailable = false;
            UnavailableReason = "ToneEngine.dll could not be loaded.";
        }
    }

    /// <summary>Records that the engine will not be started (for example --no-engine).</summary>
    public static void MarkSkipped(string reason)
    {
        IsAvailable = false;
        UnavailableReason = reason;
    }

    /// <summary>Records a failed or timed-out start. A late start that then succeeds is shut down again.</summary>
    public static void MarkFailed(string reason)
    {
        failedByWatchdog = true;
        IsAvailable = false;
        UnavailableReason = reason;
    }

    private static volatile bool failedByWatchdog;

    public static void Shutdown()
    {
        if (!IsAvailable)
        {
            return;
        }
        IsAvailable = false;
        UnavailableReason = "The engine has been shut down.";
        try
        {
            NativeMethods.tone_shutdown();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    private static void Check(string operation, int code)
    {
        if (code != NativeMethods.ToneOk)
        {
            throw new ToneEngineException(operation, code);
        }
    }

    // Power
    public static void SetPower(bool on) => Check("Set power", NativeMethods.tone_set_power(on ? 1 : 0));

    public static bool GetPower()
    {
        Check("Get power", NativeMethods.tone_get_power(out int on));
        return on != 0;
    }

    // Effects (0..10)
    public static float GetEffect(int effect)
    {
        Check("Get effect", NativeMethods.tone_get_effect(effect, out float value));
        return value;
    }

    public static void SetEffect(int effect, float value) =>
        Check("Set effect", NativeMethods.tone_set_effect(effect, value));

    // Equalizer
    public static float GetMasterGain()
    {
        Check("Get gain", NativeMethods.tone_get_master_gain(out float db));
        return db;
    }

    public static void SetMasterGain(float db) => Check("Set gain", NativeMethods.tone_set_master_gain(Math.Clamp(db, -24f, 12f)));

    public static void SetBalance(float db) => Check("Set balance", NativeMethods.tone_set_balance(Math.Clamp(db, -12f, 12f)));

    public static void SetFilterQ(float multiplier) => Check("Set filter Q", NativeMethods.tone_set_filter_q(multiplier));

    public static void SetEqBandFrequency(int band, float hz) => Check("Set band frequency", NativeMethods.tone_set_eq_band_frequency(band, hz));

    public static unsafe void SetPostEffect(int effect, bool enabled, float[] parameters)
    {
        fixed (float* p = parameters)
        {
            Check("Set effect", NativeMethods.tone_set_post_effect(effect, enabled ? 1 : 0, p, parameters.Length));
        }
    }

    internal static bool TryGetMeters(out NativeMethods.ToneMeters meters)
    {
        meters = default;
        try
        {
            return IsAvailable && NativeMethods.tone_get_meters(out meters) == NativeMethods.ToneOk;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public static int GetEqBandCount()
    {
        Check("Get EQ band count", NativeMethods.tone_get_eq_band_count(out int count));
        return count;
    }

    public static void SetEqBandCount(int count) =>
        Check("Set EQ band count", NativeMethods.tone_set_eq_band_count(count));

    public static float GetEqBandFrequency(int band)
    {
        Check("Get EQ band frequency", NativeMethods.tone_get_eq_band_frequency(band, out float hz));
        return hz;
    }

    public static float GetEqBandGain(int band)
    {
        Check("Get EQ band gain", NativeMethods.tone_get_eq_band_gain(band, out float db));
        return db;
    }

    public static void SetEqBandGain(int band, float db) =>
        Check("Set EQ band gain", NativeMethods.tone_set_eq_band_gain(band, db));

    // Spectrum: returns false when the engine is unavailable; never throws, so it is safe to poll.
    public static unsafe bool TryGetSpectrum(Span<float> values)
    {
        if (!IsAvailable)
        {
            return false;
        }
        try
        {
            fixed (float* p = values)
            {
                return NativeMethods.tone_get_spectrum(p, values.Length, out _) == NativeMethods.ToneOk;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    // Devices
    public static IReadOnlyList<DeviceInfo> GetDevices()
    {
        Check("List devices", NativeMethods.tone_refresh_devices(out int count));
        var devices = new List<DeviceInfo>(count);
        for (int i = 0; i < count; i++)
        {
            Check("Read device flags", NativeMethods.tone_get_device_flags(i, out int flags));
            devices.Add(new DeviceInfo(
                ReadDeviceText(i, NativeMethods.DeviceId),
                ReadDeviceText(i, NativeMethods.DeviceName),
                ReadDeviceText(i, NativeMethods.DeviceFormFactor),
                flags));
        }
        return devices;
    }

    public static void SetOutput(string deviceId) => Check("Set output", NativeMethods.tone_set_output(deviceId));

    // Presets
    public static void LoadPreset(string path) => Check("Load preset", NativeMethods.tone_load_preset(path));

    public static void SavePreset(string name, string dir) => Check("Save preset", NativeMethods.tone_save_preset(name, dir));

    public static void ExportPreset(string sourcePath, string name, string dir) =>
        Check("Export preset", NativeMethods.tone_export_preset(sourcePath, name, dir));

    public static string ImportPreset(string file, string presetsDir)
    {
        var buffer = new char[260];
        Check("Import preset", NativeMethods.tone_import_preset(file, presetsDir, buffer, buffer.Length));
        int end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end < 0 ? buffer.Length : end);
    }

    public static string? GetPresetName(string path)
    {
        var buffer = new char[260];
        if (NativeMethods.tone_get_preset_name(path, buffer, buffer.Length) != NativeMethods.ToneOk)
        {
            return null;
        }
        int end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end < 0 ? buffer.Length : end);
    }

    public static void SetDeviceExcluded(string deviceId, bool excluded) =>
        Check("Exclude device", NativeMethods.tone_set_device_excluded(deviceId, excluded ? 1 : 0));

    public static void SetDevicePriority(string deviceId, int newIndex) =>
        Check("Set priority", NativeMethods.tone_set_device_priority(deviceId, newIndex));

    public static void SetPrioritizeNewDevices(bool enabled) =>
        Check("Prioritize new devices", NativeMethods.tone_set_prioritize_new_devices(enabled ? 1 : 0));

    public static void ForgetDevice(string deviceId) => Check("Forget device", NativeMethods.tone_forget_device(deviceId));

    public static void SelectPreferredOutput() =>
        Check("Select output", NativeMethods.tone_select_preferred_output());

    private static string ReadDeviceText(int index, int field)
    {
        var buffer = new char[512];
        Check("Read device text", NativeMethods.tone_get_device_text(index, field, buffer, buffer.Length));
        int end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end < 0 ? buffer.Length : end);
    }
}
