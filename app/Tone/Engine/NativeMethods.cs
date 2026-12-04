using System.Runtime.InteropServices;

namespace Tone.Engine;

/// <summary>P/Invoke bindings for the flat C API in engine/ToneEngine/include/tone.h.</summary>
internal static partial class NativeMethods
{
    private const string Dll = "ToneEngine";

    public const int ToneOk = 0;
    public const int ToneErrNotInitialized = -1;
    public const int ToneErrInitFailed = -2;
    public const int ToneErrInvalidArg = -3;

    [LibraryImport(Dll)]
    public static partial int tone_api_version();

    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf8)]
    public static partial string tone_version();

    [LibraryImport(Dll)]
    public static partial int tone_init();

    [LibraryImport(Dll)]
    public static partial void tone_shutdown();

    [LibraryImport(Dll)]
    public static partial int tone_set_power(int on);

    [LibraryImport(Dll)]
    public static partial int tone_get_power(out int on);
}
