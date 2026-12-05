using System.Diagnostics;
using Microsoft.Win32;
using Tone.Diagnostics;

namespace Tone.Services;

/// <summary>Detects and installs the virtual audio device (FxSound Audio Enhancer driver) Tone routes audio through.</summary>
public static class DriverSetup
{
    /// <summary>True when an active or inactive render endpoint of the virtual device exists.</summary>
    public static bool IsDeviceInstalled()
    {
        try
        {
            using var render = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render");
            if (render == null)
            {
                return true; // Can't tell: let the engine try.
            }
            foreach (var name in render.GetSubKeyNames())
            {
                using var props = render.OpenSubKey(name + @"\Properties");
                if (props == null)
                {
                    continue;
                }
                foreach (var value in props.GetValueNames())
                {
                    if (props.GetValue(value) is string s && s.Contains("FxSound Audio Enhancer", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
        catch (Exception ex)
        {
            Log.Error("Driver check", ex);
            return true;
        }
    }

    private static string ScriptPath => Path.Combine(AppContext.BaseDirectory, "Driver", "install-driver.ps1");

    /// <summary>Runs the bundled install script elevated (one UAC prompt). Returns true if it exited with 0.</summary>
    public static async Task<bool> InstallAsync()
    {
        if (!File.Exists(ScriptPath))
        {
            Log.Info("Driver script missing: " + ScriptPath);
            return false;
        }
        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{ScriptPath}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi);
            if (p == null)
            {
                return false;
            }
            await p.WaitForExitAsync();
            Log.Info($"Driver install exited with {p.ExitCode}");
            return p.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Log.Error("Driver install", ex);
            return false;
        }
    }
}

/// <summary>FxSound and Tone share the driver; only one may process audio at a time.</summary>
public static class FxSoundGuard
{
    public static bool IsRunning()
    {
        try
        {
            return Process.GetProcessesByName("FxSound").Length > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static async Task CloseAsync()
    {
        foreach (var p in Process.GetProcessesByName("FxSound"))
        {
            try
            {
                p.CloseMainWindow();
                if (!await Task.Run(() => p.WaitForExit(3000)))
                {
                    p.Kill();
                    await p.WaitForExitAsync();
                }
            }
            catch (Exception ex)
            {
                Log.Error("Close FxSound", ex);
            }
            finally
            {
                p.Dispose();
            }
        }
        // FxSound restores the default device as it exits; give Windows a moment.
        await Task.Delay(800);
    }
}
