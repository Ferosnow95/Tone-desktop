using System.Runtime.InteropServices;

namespace Tone.Audio;

// Minimal Core Audio interop for per-endpoint volume, mute and peak meters.
// Device ids are the endpoint ids the engine reports.

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorCom;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out int state);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey(string format, int id)
{
    public Guid Format = new(format);
    public int Id = id;
}

/// <summary>PROPVARIANT: the type, then the value at offset 8.</summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropVariant
{
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public IntPtr Pointer;
    [FieldOffset(8)] public int Number;
}

[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out PropertyKey key);
    [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid context);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
    [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
    [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    [PreserveSig] int GetPeakValue(out float peak);
    [PreserveSig] int GetMeteringChannelCount(out uint count);
    [PreserveSig] int GetChannelsPeakValues(uint count, [Out, MarshalAs(UnmanagedType.LPArray)] float[] peaks);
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
