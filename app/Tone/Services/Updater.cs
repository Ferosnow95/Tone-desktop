using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Microsoft.Win32;
using Tone.Diagnostics;

namespace Tone.Services;

public sealed record UpdateInfo(Version Version, string Tag, string? SetupUrl, string? ZipUrl, string Notes);

/// <summary>
/// Updates from GitHub Releases (Ferosnow95/Tone-desktop). Installed copies download and run the new
/// setup silently; portable copies download the zip and swap their files after Tone exits.
/// </summary>
public static class Updater
{
    private const string LatestUrl = "https://api.github.com/repos/Ferosnow95/Tone-desktop/releases/latest";
    private static readonly HttpClient s_http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Tone", CurrentVersion.ToString()));
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return c;
    }

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }
    }

    /// <summary>Builds from the development branches carry "-test" and give way to the release of the same number.</summary>
    public static bool IsTestBuild =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Contains("-test") == true;

    public static string DisplayVersion => IsTestBuild ? $"{CurrentVersion} (test build)" : CurrentVersion.ToString(3);

    /// <summary>True when this copy was installed by Tone-Setup (Program Files), false for the portable zip.</summary>
    public static bool IsInstalled
    {
        get
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"Software\Tone");
                var dir = key?.GetValue("InstallDir") as string;
                return dir != null && Path.GetFullPath(dir).TrimEnd('\\').Equals(AppContext.BaseDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>Why the last check could not be made; null when it was.</summary>
    public static string? CheckError { get; private set; }

    public static async Task<UpdateInfo?> CheckAsync()
    {
        CheckError = null;
        try
        {
            using var doc = JsonDocument.Parse(await s_http.GetStringAsync(LatestUrl));
            var root = doc.RootElement;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v'), out var version))
            {
                return null;
            }
            string? setup = null, zip = null;
            foreach (var a in root.GetProperty("assets").EnumerateArray())
            {
                string name = a.GetProperty("name").GetString() ?? "";
                string url = a.GetProperty("browser_download_url").GetString() ?? "";
                if (name.StartsWith("Tone-Setup", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    setup = url;
                }
                else if (name.Equals("Tone-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                {
                    zip = url;
                }
            }
            string notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            var info = new UpdateInfo(version, tag, setup, zip, notes);
            Log.Info($"Update check: current {CurrentVersion}, latest {version}");
            return Core.Versions.Newer(version, CurrentVersion, IsTestBuild) ? info : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // offline or rate limited: nothing is wrong with Tone, and the next start asks again
            Log.Info("Update check could not reach GitHub: " + ex.Message);
            CheckError = ex.Message;
            return null;
        }
        catch (Exception ex)
        {
            Log.Error("Update check", ex);
            CheckError = ex.Message;
            return null;
        }
    }

    /// <summary>Downloads and starts the update. Returns true when Tone should now exit.</summary>
    public static async Task<bool> InstallAsync(UpdateInfo info, IProgress<double>? progress = null)
    {
        string dir = Path.Combine(Path.GetTempPath(), "ToneUpdate", info.Version.ToString());
        Directory.CreateDirectory(dir);
        try
        {
            if (IsInstalled && info.SetupUrl != null)
            {
                string setup = Path.Combine(dir, "Tone-Setup.exe");
                await DownloadAsync(info.SetupUrl, setup, progress);
                // The installer closes Tone, updates in place and starts it again (postinstall entry).
                Process.Start(new ProcessStartInfo(setup, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = true });
                return true;
            }
            if (info.ZipUrl != null)
            {
                string zip = Path.Combine(dir, "Tone-win-x64.zip");
                await DownloadAsync(info.ZipUrl, zip, progress);
                string staged = Path.Combine(dir, "files");
                if (Directory.Exists(staged))
                {
                    Directory.Delete(staged, true);
                }
                ZipFile.ExtractToDirectory(zip, staged);
                string script = Path.Combine(dir, "apply-update.ps1");
                string target = AppContext.BaseDirectory.TrimEnd('\\');
                File.WriteAllText(script, $$"""
                    $ErrorActionPreference = 'Stop'
                    Wait-Process -Id {{Environment.ProcessId}} -ErrorAction SilentlyContinue
                    Start-Sleep -Milliseconds 500
                    Copy-Item -Path '{{staged}}\*' -Destination '{{target}}' -Recurse -Force
                    Start-Process -FilePath '{{target}}\Tone.exe'
                    """);
                Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                return true;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Update install", ex);
        }
        return false;
    }

    private static async Task DownloadAsync(string url, string file, IProgress<double>? progress)
    {
        using var response = await s_http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? 0;
        await using var input = await response.Content.ReadAsStreamAsync();
        await using var output = File.Create(file);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await input.ReadAsync(buffer)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read));
            done += read;
            if (total > 0)
            {
                progress?.Report((double)done / total);
            }
        }
    }
}

/// <summary>"Start with Windows" through the current user's Run key.</summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("Tone") != null;
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                key.SetValue("Tone", $"\"{Path.Combine(AppContext.BaseDirectory, "Tone.exe")}\" --minimized");
            }
            else
            {
                key.DeleteValue("Tone", false);
            }
        }
        catch (Exception ex)
        {
            Log.Failure("Start with Windows", ex);
        }
    }
}
