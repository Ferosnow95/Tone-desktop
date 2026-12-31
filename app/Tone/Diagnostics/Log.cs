using System.Text;

namespace Tone.Diagnostics;

/// <summary>Thread-safe append-only log at %LOCALAPPDATA%\Tone\tone.log. Never throws.</summary>
internal static class Log
{
    private static readonly object Gate = new();
    private static string? _path;

    public static string Path
    {
        get
        {
            if (_path is not null)
            {
                return _path;
            }
            try
            {
                var dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tone");
                Directory.CreateDirectory(dir);
                _path = System.IO.Path.Combine(dir, "tone.log");
            }
            catch
            {
                _path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tone.log");
            }
            return _path;
        }
    }

    /// <summary>Something the user asked for did not happen: logged, and listed in the event log under Settings, Diagnostics.</summary>
    public static void Failure(string what, Exception ex)
    {
        Error(what, ex);
        Core.ReassertLog.Add("error", null, null, what + " failed", ex.Message);
    }

    public static void Info(string message) => Write("[app] " + message);

    public static void Error(string context, Exception ex) => Write($"[app] ERROR {context}: {ex}");

    private static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                File.AppendAllText(Path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never break the app.
        }
    }
}
