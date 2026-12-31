using System.Runtime.InteropServices;

internal static partial class NoAudio
{
    [LibraryImport("ToneEngine")] private static partial int tone_init();
    [LibraryImport("ToneEngine")] private static partial int tone_refresh_devices(out int count);
    [LibraryImport("ToneEngine")] private static partial void tone_shutdown();

    public static int Run()
    {
        var code = tone_init();
        var devices = 0;
        var listed = code == 0 ? tone_refresh_devices(out devices) : code;
        Console.WriteLine($"tone_init returned {code}; device list {listed}, {devices} devices");
        tone_shutdown();
        Console.WriteLine("shut down without a crash");
        return 0;
    }
}
