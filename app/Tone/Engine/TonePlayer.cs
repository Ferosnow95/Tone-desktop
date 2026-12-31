using System.Runtime.InteropServices;
using Tone.Audio;
using Tone.Core;

namespace Tone.Engine;

[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient
{
    [PreserveSig] int Initialize(int shareMode, uint flags, long bufferDuration, long periodicity, ref WaveFormat format, IntPtr session);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int shareMode, ref WaveFormat format, IntPtr closest);
    [PreserveSig] int GetMixFormat(out IntPtr format);
    [PreserveSig] int GetDevicePeriod(out long standard, out long minimum);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr handle);
    [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioRenderClient
{
    [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
    [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct WaveFormat
{
    public ushort Tag, Channels;
    public uint Rate, BytesPerSecond;
    public ushort BlockAlign, Bits, Extra;
}

/// <summary>
/// Plays the tone of a hearing test step straight to the output's own endpoint, past Tone's processing:
/// <see cref="Show"/> after every answer, <see cref="Stop"/> when the screen goes away or on Cancel.
/// </summary>
public sealed class HearingTonePlayer(string deviceId) : IDisposable
{
    private const int Rate = 48000;
    private const uint Convert = 0x80000000 /* AUTOCONVERTPCM */ | 0x08000000 /* SRC_DEFAULT_QUALITY */;
    private readonly HearingTone _tone = new(Rate);
    private volatile bool _running;
    private Thread? _thread;

    public bool Show(HearingStaircase step)
    {
        if (step.Done) { Stop(); return true; }
        _tone.Freq = step.Freq;
        _tone.RightEar = step.RightEar;
        _tone.LevelDb = step.LevelDb;
        return _running || Start();
    }

    private bool Start()
    {
        Stop();
        var started = new ManualResetEventSlim();
        var ok = false;
        _running = true;
        _thread = new Thread(() =>
        {
            IAudioClient? client = null;
            try
            {
                var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (enumerator.GetDevice(deviceId, out var device) != 0) return;
                var iid = typeof(IAudioClient).GUID;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out var o) != 0) return;
                client = (IAudioClient)o;
                var format = new WaveFormat { Tag = 3, Channels = 2, Rate = Rate, Bits = 32, BlockAlign = 8, BytesPerSecond = Rate * 8 };
                // 100 ms of buffer, so that Cancel is heard at once
                if (client.Initialize(0, Convert, 1_000_000, 0, ref format, IntPtr.Zero) < 0) return;
                var service = typeof(IAudioRenderClient).GUID;
                if (client.GetBufferSize(out var size) < 0 || client.GetService(ref service, out var s) < 0) return;
                var render = (IAudioRenderClient)s;
                var pcm = new float[size * 2];
                if (client.Start() < 0) return;
                ok = true;
                started.Set();
                while (_running && client.GetCurrentPadding(out var padding) >= 0)
                {
                    var frames = (int)(size - padding);
                    if (frames > 0 && render.GetBuffer((uint)frames, out var data) >= 0)
                    {
                        _tone.Fill(pcm, frames);
                        Marshal.Copy(pcm, 0, data, frames * 2);
                        render.ReleaseBuffer((uint)frames, 0);
                    }
                    Thread.Sleep(10);
                }
            }
            // an id Windows does not know throws ArgumentException, which would end the program from this thread
            catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException)
            {
                ReassertLog.Add("hearing", null, null, "the test tone could not be played", e.Message);
            }
            finally
            {
                client?.Stop();
                client?.Reset();
                _running = false;
                started.Set();
            }
        }) { IsBackground = true, Name = "tone-hearing" };
        _thread.Start();
        started.Wait(2000);
        return ok;
    }

    public void Stop()
    {
        _running = false;
        _thread?.Join(500);
        _thread = null;
    }

    public void Dispose() => Stop();
}
