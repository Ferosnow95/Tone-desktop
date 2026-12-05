using System.Runtime.InteropServices;

namespace Tone.Audio;

// Minimal Core Audio interop for per-endpoint volume, mute and peak meters.
// Device ids are the endpoint ids the engine reports.

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorCom;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    int RegisterControlChangeNotify(IntPtr notify);
    int UnregisterControlChangeNotify(IntPtr notify);
    int GetChannelCount(out uint count);
    int SetMasterVolumeLevel(float levelDb, ref Guid context);
    int SetMasterVolumeLevelScalar(float level, ref Guid context);
    int GetMasterVolumeLevel(out float levelDb);
    int GetMasterVolumeLevelScalar(out float level);
    int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
    int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
    int GetChannelVolumeLevel(uint channel, out float levelDb);
    int GetChannelVolumeLevelScalar(uint channel, out float level);
    int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
    int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    int GetPeakValue(out float peak);
    int GetMeteringChannelCount(out uint count);
    int GetChannelsPeakValues(uint count, [Out, MarshalAs(UnmanagedType.LPArray)] float[] peaks);
}

/// <summary>Volume, mute and peak meters for one playback endpoint. Every call is safe: failures return defaults.</summary>
public static class CoreAudio
{
    private const int ClsCtxAll = 23;
    private static Guid s_context = Guid.Empty;
    private static readonly Dictionary<string, IAudioEndpointVolume> s_volumes = [];
    private static readonly Dictionary<string, IAudioMeterInformation> s_meters = [];

    private static T? Activate<T>(string deviceId, Dictionary<string, T> cache, Guid iid) where T : class
    {
        if (string.IsNullOrEmpty(deviceId))
        {
            return null;
        }
        if (cache.TryGetValue(deviceId, out var cached))
        {
            return cached;
        }
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (enumerator.GetDevice(deviceId, out var device) != 0 || device is null)
            {
                return null;
            }
            if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out object iface) != 0)
            {
                return null;
            }
            var result = (T)iface;
            cache[deviceId] = result;
            return result;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IAudioEndpointVolume? Volume(string id) =>
        Activate(id, s_volumes, typeof(IAudioEndpointVolume).GUID);

    private static IAudioMeterInformation? Meter(string id) =>
        Activate(id, s_meters, typeof(IAudioMeterInformation).GUID);

    /// <summary>Volume 0..100, or null if unavailable.</summary>
    public static int? GetVolume(string deviceId)
    {
        try
        {
            var v = Volume(deviceId);
            return v != null && v.GetMasterVolumeLevelScalar(out float level) == 0 ? (int)Math.Round(level * 100) : null;
        }
        catch (Exception)
        {
            Forget(deviceId);
            return null;
        }
    }

    public static void SetVolume(string deviceId, int volume)
    {
        try
        {
            Volume(deviceId)?.SetMasterVolumeLevelScalar(Math.Clamp(volume, 0, 100) / 100f, ref s_context);
        }
        catch (Exception)
        {
            Forget(deviceId);
        }
    }

    public static bool GetMute(string deviceId)
    {
        try
        {
            var v = Volume(deviceId);
            return v != null && v.GetMute(out bool mute) == 0 && mute;
        }
        catch (Exception)
        {
            Forget(deviceId);
            return false;
        }
    }

    public static void SetMute(string deviceId, bool mute)
    {
        try
        {
            Volume(deviceId)?.SetMute(mute, ref s_context);
        }
        catch (Exception)
        {
            Forget(deviceId);
        }
    }

    /// <summary>Left and right peak (0..1) of what the endpoint is playing. Mono devices report the same value twice.</summary>
    public static (float Left, float Right) GetPeaks(string deviceId)
    {
        try
        {
            var m = Meter(deviceId);
            if (m == null || m.GetMeteringChannelCount(out uint count) != 0 || count == 0)
            {
                return (0, 0);
            }
            var peaks = new float[count];
            if (m.GetChannelsPeakValues(count, peaks) != 0)
            {
                return (0, 0);
            }
            return count == 1 ? (peaks[0], peaks[0]) : (peaks[0], peaks[1]);
        }
        catch (Exception)
        {
            Forget(deviceId);
            return (0, 0);
        }
    }

    public static void Forget(string deviceId)
    {
        s_volumes.Remove(deviceId);
        s_meters.Remove(deviceId);
    }
}
