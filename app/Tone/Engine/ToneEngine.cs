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
