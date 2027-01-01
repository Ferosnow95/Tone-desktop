using System.Runtime.InteropServices;
using Tone.Core;
using Tone.Diagnostics;

namespace Tone.Audio;

// IPolicyConfig (undocumented, used by the Sound control panel). Only the last two methods are called;
// the others are placeholders that keep the vtable order.
[ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    void GetMixFormat();
    void GetDeviceFormat();
    void ResetDeviceFormat();
    void SetDeviceFormat();
    void GetProcessingPeriod();
    void SetProcessingPeriod();
    void GetShareMode();
    void SetShareMode();
    void GetPropertyValue();
    void SetPropertyValue();
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
}

[ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
internal class PolicyConfigClient;

/// <summary>Windows' own list of playback and recording devices: which are on, which is the default, and switching both.</summary>
public static class Endpoints
{
    private const int Render = 0, Capture = 1;
    private const int StateActive = 1, StateDisabled = 2;
    private const ushort VtLpwstr = 31, VtUi4 = 19;
    private static readonly string[] Forms =
        ["RemoteNetworkDevice", "Speakers", "LineLevel", "Headphones", "Microphone", "Headset", "Handset",
         "UnknownDigitalPassthrough", "SPDIF", "DigitalAudioDisplayDevice", ""];
    private static bool s_failed;

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    /// <summary>
    /// The active and disabled devices, new ones in name order; null when Windows could not be asked, so the caller
    /// keeps what it had. Tone's own virtual device is left out unless <paramref name="includeOwn"/>.
    /// </summary>
    public static List<WindowsEntry>? Enumerate(bool inputs, bool includeOwn = false)
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(inputs ? Capture : Render, StateActive | StateDisabled, out var devices));
            Marshal.ThrowExceptionForHR(devices.GetCount(out uint count));
            var list = new List<WindowsEntry>();
            for (uint i = 0; i < count; i++)
            {
                // one device that vanishes while being read does not spoil the list
                if (devices.Item(i, out var device) != 0 || device.GetId(out var id) != 0 || device.GetState(out int state) != 0
                    || device.OpenPropertyStore(0, out var store) != 0)
                {
                    continue;
                }
                string description = Text(store, "a45c254e-df1c-4efd-8020-67d146a850e0", 2);
                string adapter = Text(store, "026e516e-b814-414b-83cd-856d6fef4822", 2);
                string name = Text(store, "a45c254e-df1c-4efd-8020-67d146a850e0", 14);
                if (name.Length == 0)
                {
                    name = adapter.Length == 0 ? description : $"{description} ({adapter})";
                }
                if (!includeOwn && (name + adapter).Contains("FxSound Audio Enhancer", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                list.Add(new WindowsEntry(id, name, Form(store), state == StateDisabled));
            }
            s_failed = false;
            return list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex)
        {
            // once, not every two seconds
            if (!s_failed)
            {
                s_failed = true;
                Log.Error("List audio devices", ex);
            }
            return null;
        }
    }

    private static string Text(IPropertyStore store, string format, int id)
    {
        var key = new PropertyKey(format, id);
        if (store.GetValue(ref key, out var value) != 0)
        {
            return "";
        }
        try
        {
            return value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Pointer) ?? "" : "";
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    private static string Form(IPropertyStore store)
    {
        var key = new PropertyKey("1da5d803-d492-4edd-8c23-e0c0ffee7f0e", 0);
        if (store.GetValue(ref key, out var value) != 0)
        {
            return "";
        }
        int number = value.Type == VtUi4 ? value.Number : -1;
        PropVariantClear(ref value);
        return number >= 0 && number < Forms.Length ? Forms[number] : "";
    }

    /// <summary>The default playback or recording device (console role), or null.</summary>
    public static string? Default(bool inputs)
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            return enumerator.GetDefaultAudioEndpoint(inputs ? Capture : Render, 0, out var device) == 0 && device.GetId(out var id) == 0 ? id : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Makes it the default device for all three roles.</summary>
    public static bool SetDefault(string id)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            bool ok = true;
            for (int role = 0; role < 3; role++)
            {
                int hr = policy.SetDefaultEndpoint(id, role);
                Log.Info($"SetDefaultEndpoint {id} role={role} hr=0x{hr:X8}");
                ok &= hr == 0;
            }
            return ok;
        }
        catch (Exception ex)
        {
            Log.Error("Set default device", ex);
            return false;
        }
    }

    /// <summary>Enables or disables a device in Windows, like the Sound control panel does. Returns the HRESULT.</summary>
    public static int SetEnabled(string id, bool enabled)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            int hr = policy.SetEndpointVisibility(id, enabled ? 1 : 0);
            Log.Info($"SetEndpointVisibility {id} {enabled} hr=0x{hr:X8}");
            return hr;
        }
        catch (Exception ex)
        {
            Log.Error("Enable endpoint", ex);
            return ex.HResult;
        }
    }

    public static bool SameId(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
