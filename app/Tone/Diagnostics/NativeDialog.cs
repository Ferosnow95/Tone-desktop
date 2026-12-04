using System.Runtime.InteropServices;

namespace Tone.Diagnostics;

internal static partial class NativeDialog
{
    private const uint MbOk = 0x0;
    private const uint MbIconError = 0x10;

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint hWnd, string text, string caption, uint type);

    /// <summary>Shows a native error box; safe to call before any window exists.</summary>
    public static void ShowError(string title, string message)
    {
        try
        {
            MessageBoxW(0, message, title, MbOk | MbIconError);
        }
        catch
        {
        }
    }

    public static void ShowFailure(string context, Exception ex) =>
        ShowError("Tone", $"{context}\n\n{ex.Message}\n\nLog: {Log.Path}");
}
