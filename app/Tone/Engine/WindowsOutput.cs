using Microsoft.Win32;
using Tone.Audio;
using Tone.Core;

namespace Tone.Engine;

/// <summary>What Windows says about an output endpoint. The volume is read from the control thread only.</summary>
public sealed class WindowsOutput
{
    private const string Render = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\";
    private const string EnumeratorKey = "{a45c254e-df1c-4efd-8020-67d146a850e0},24";

    private string _id = "";
    private IAudioEndpointVolume? _volume;

    /// <summary>Headsets, headphones and anything over Bluetooth count as headphones; the user can say otherwise per output.</summary>
    public static RouteInfo Route(string id, string name, string formFactor)
    {
        var bluetooth = IsBluetooth(id);
        var headphones = bluetooth || formFactor is "Headphones" or "Headset" or "Handset";
        return new RouteInfo(headphones ? DeviceClass.Headphones : DeviceClass.Speaker,
            bluetooth ? "Bluetooth" : headphones ? "Wired" : "speaker", name, id);
    }

    private static bool IsBluetooth(string id)
    {
        try
        {
            var guid = id[(id.LastIndexOf('.') + 1)..];
            using var key = Registry.LocalMachine.OpenSubKey(Render + guid + @"\Properties");
            return key?.GetValue(EnumeratorKey) is string e && e.StartsWith("BTH", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    /// <summary>The endpoint's volume as steps out of 100 and in dB; full volume when it cannot be read.</summary>
    public (int Index, int Max, float Db) Volume(RouteInfo route)
    {
        try
        {
            if (route.Address != _id || _volume == null)
            {
                _id = route.Address;
                _volume = null;
                var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                var iid = typeof(IAudioEndpointVolume).GUID;
                if (enumerator.GetDevice(_id, out var device) == 0 && device.Activate(ref iid, 23, IntPtr.Zero, out var o) == 0)
                    _volume = (IAudioEndpointVolume)o;
            }
            if (_volume == null || _volume.GetMasterVolumeLevelScalar(out var level) != 0) return (100, 100, 0f);
            if (_volume.GetMute(out var muted) == 0 && muted) return (0, 100, float.NegativeInfinity);
            var db = _volume.GetMasterVolumeLevel(out var d) == 0 ? d : float.NaN;
            return ((int)Math.Round(level * 100), 100, db);
        }
        catch (Exception)
        {
            _volume = null;
            return (100, 100, 0f);
        }
    }
}
