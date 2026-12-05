using System.Runtime.InteropServices;
using Microsoft.Win32;
using Tone.Diagnostics;

namespace Tone.Audio;

/// <summary>A Windows audio endpoint (output or input) and whether Windows has it enabled.</summary>
public sealed record Endpoint(string Id, string Name, string Adapter, bool IsInput, bool Enabled)
{
    public string FullName => string.IsNullOrEmpty(Adapter) ? Name : $"{Name} ({Adapter})";
}

// IPolicyConfig (undocumented, used by the Sound control panel). Only the last two methods are called;
// the others are placeholders that keep the vtable order.
[ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    int GetMixFormat();
    int GetDeviceFormat();
    int ResetDeviceFormat();
    int SetDeviceFormat();
    int GetProcessingPeriod();
    int SetProcessingPeriod();
    int GetShareMode();
    int SetShareMode();
    int GetPropertyValue();
    int SetPropertyValue();
    int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
}

[ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
internal class PolicyConfigClient;

/// <summary>Lists render and capture endpoints (active or disabled) and enables or disables them in Windows.</summary>
public static class Endpoints
{
    private const string Root = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\";
    private const string NameKey = "{a45c254e-df1c-4efd-8020-67d146a850e0},2";
    private const string AdapterKey = "{b3f8fa53-0004-438e-9003-51a46e139bfc},6";
    private const int StateActive = 1;
    private const int StateDisabled = 2;

    public static List<Endpoint> List(bool inputs)
    {
        var list = new List<Endpoint>();
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(Root + (inputs ? "Capture" : "Render"));
            if (root == null)
            {
                return list;
            }
            foreach (var guid in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(guid);
                using var props = root.OpenSubKey(guid + @"\Properties");
                if (key?.GetValue("DeviceState") is not int state || props == null)
                {
                    continue;
                }
                state &= 0xF;
                if (state != StateActive && state != StateDisabled)
                {
                    continue;
                }
                string name = props.GetValue(NameKey) as string ?? "";
                string adapter = props.GetValue(AdapterKey) as string ?? "";
                if (adapter.Contains("FxSound Audio Enhancer", StringComparison.OrdinalIgnoreCase))
                {
                    continue; // Tone's own virtual device.
                }
                string id = (inputs ? "{0.0.1.00000000}." : "{0.0.0.00000000}.") + guid.ToLowerInvariant();
                list.Add(new Endpoint(id, name, adapter, inputs, state == StateActive));
            }
        }
        catch (Exception ex)
        {
            Log.Error("List endpoints", ex);
        }
        return list.OrderBy(e => e.FullName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Enables or disables an endpoint in Windows, like the Sound control panel does.</summary>
    public static bool SetEnabled(string id, bool enabled)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            int hr = policy.SetEndpointVisibility(id, enabled ? 1 : 0);
            Log.Info($"SetEndpointVisibility {id} {enabled} hr=0x{hr:X8}");
            return hr == 0;
        }
        catch (Exception ex)
        {
            Log.Error("Enable endpoint", ex);
            return false;
        }
    }

    public static bool SameId(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
