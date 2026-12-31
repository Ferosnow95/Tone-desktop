using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

/// <summary>
/// The chain in real time: 480 frames every 10 ms at 48 kHz from a time-critical thread, everything on, while this
/// thread polls and edits as the app does. <c>soak &lt;minutes&gt; &lt;compander 0|1&gt;</c>.
/// </summary>
internal static partial class Soak
{
    [LibraryImport("kernel32")] private static partial nint GetCurrentThread();
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetThreadPriority(nint thread, int priority);
    [LibraryImport("kernel32", EntryPoint = "CreateWaitableTimerExW")] private static partial nint CreateTimer(nint security, nint name, uint flags, uint access);
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWaitableTimer(nint timer, in long due, int period, nint routine, nint arg, [MarshalAs(UnmanagedType.Bool)] bool resume);
    [LibraryImport("kernel32")] private static partial uint WaitForSingleObject(nint handle, uint ms);
    [LibraryImport("ToneEngine")] private static unsafe partial int tone_chain_test_process(float* samples, int frames, int channels, int rate);

    private const int Rate = 48000, Frames = 480;

    private sealed class Counts
    {
        public long Callbacks, Late, Slow, Refused, NonFinite;
        public double WorstMs, WorstLateMs, BusyMs;
    }

    public static int Run(Harness h, double minutes, bool compander)
    {
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        var (profile, env) = Cases.Everything(h.Assets, compander);
        h.Control.SetVolume(20, 20);
        h.Apply(profile, env);
        var audio = Harness.Stimulus(Rate, 10, .9f);
        var counts = new Counts();
        var stop = false;
        var priority = !OperatingSystem.IsWindows();
        var thread = new Thread(() => Play(audio, counts, ref stop, ref priority)) { IsBackground = true };
        thread.Start();

        var clock = Stopwatch.StartNew();
        var peaks = new float[6];
        var tap = new float[8192];
        var total = TimeSpan.FromMinutes(minutes);
        var warm = TimeSpan.FromSeconds(Math.Min(60, total.TotalSeconds / 4));
        long? first = null;
        var missedAtStart = h.Chain.Read().MissedBlocks;
        var (edits, nextEdit, nextReport, failed, invalid) = (0, 10.0, 60.0, false, false);
        while (clock.Elapsed < total)
        {
            Thread.Sleep(50);
            h.Control.Poll();
            h.Chain.TakePeaks(peaks);
            h.Chain.ReadTap(tap);
            var info = h.Chain.Read();
            failed |= h.Control.Failed != null;
            invalid |= info.Invalid;
            if (first == null && clock.Elapsed >= warm) first = Memory();
            if (clock.Elapsed.TotalSeconds >= nextEdit)
            {
                nextEdit += 10;
                h.Apply(profile with { Tone = profile.Tone with { Balance = ++edits % 2 == 0 ? 10 : 20 } }, env);
            }
            if (clock.Elapsed.TotalSeconds >= nextReport)
            {
                nextReport += 60;
                Console.WriteLine($"minute {clock.Elapsed.TotalMinutes,3:0}: callbacks {counts.Callbacks}, late {counts.Late}, missed blocks {info.MissedBlocks - missedAtStart}, " +
                    $"load {info.LoadPercent:0}%, private {Memory() / 1048576.0:0.0} MB, " +
                    $".NET heap {GC.GetGCMemoryInfo().TotalCommittedBytes / 1048576.0:0.0} MB");
            }
        }
        var last = Memory();
        var missed = h.Chain.Read().MissedBlocks - missedAtStart;
        Volatile.Write(ref stop, true);
        thread.Join();

        Console.WriteLine();
        Console.WriteLine($"soak {minutes} min, 48 kHz, 480 frames every 10 ms, everything on {(compander ? "with" : "without")} the compander, {edits} edits");
        Console.WriteLine($"time-critical thread: {(priority ? "yes" : "NO")}");
        Console.WriteLine($"callbacks {counts.Callbacks} of {(long)(total.TotalSeconds * 100)} due");
        Console.WriteLine($"late (done more than 10 ms after due) {counts.Late}, worst {counts.WorstLateMs:0.00} ms");
        Console.WriteLine($"processing alone over 10 ms {counts.Slow}, worst {counts.WorstMs:0.00} ms, mean {counts.BusyMs / Math.Max(1, counts.Callbacks):0.000} ms");
        Console.WriteLine($"missed blocks {missed}");
        Console.WriteLine($"non-finite samples {counts.NonFinite}, refused callbacks {counts.Refused}, chain invalid {invalid}, control failed {failed}");
        Console.WriteLine($"private memory {first / 1048576.0:0.0} MB after {warm.TotalSeconds:0} s, {last / 1048576.0:0.0} MB at the end, growth {(last - first) / 1048576.0:+0.0;-0.0} MB");
        var ok = counts.NonFinite == 0 && counts.Refused == 0 && !failed && !invalid;
        Console.WriteLine(ok ? "PASS" : "FAIL");
        return ok ? 0 : 1;
    }

    private static long Memory()
    {
        using var p = Process.GetCurrentProcess();
        return p.PrivateMemorySize64;
    }

    private static unsafe void Play(float[] audio, Counts c, ref bool stop, ref bool priority)
    {
        nint timer = 0;
        if (OperatingSystem.IsWindows())
        {
            priority = SetThreadPriority(GetCurrentThread(), 15);
            // high resolution, all access
            timer = CreateTimer(0, 0, 2, 0x1F0003);
        }
        var block = new float[Frames * 2];
        var ticksPerMs = Stopwatch.Frequency / 1000.0;
        var start = Stopwatch.GetTimestamp();
        var at = 0;
        fixed (float* p = block)
        {
            for (long n = 1; !Volatile.Read(ref stop); n++)
            {
                var due = start + (long)(n * 10 * ticksPerMs);
                var wait = (due - Stopwatch.GetTimestamp()) / ticksPerMs;
                if (wait > 0)
                {
                    // negative: relative, in 100 ns
                    if (timer != 0 && SetWaitableTimer(timer, -(long)(wait * 10_000), 0, 0, 0, false)) WaitForSingleObject(timer, 1000);
                    else Thread.Sleep((int)Math.Ceiling(wait));
                }
                Array.Copy(audio, at, block, 0, block.Length);
                at = (at + block.Length) % (audio.Length - audio.Length % block.Length);
                var begin = Stopwatch.GetTimestamp();
                if (tone_chain_test_process(p, Frames, 2, Rate) != 0) c.Refused++;
                var end = Stopwatch.GetTimestamp();
                foreach (var v in block)
                    if (!float.IsFinite(v)) c.NonFinite++;
                var took = (end - begin) / ticksPerMs;
                var behind = (end - due) / ticksPerMs;
                c.Callbacks++;
                c.BusyMs += took;
                c.WorstMs = Math.Max(c.WorstMs, took);
                c.WorstLateMs = Math.Max(c.WorstLateMs, behind);
                if (took > 10) c.Slow++;
                if (behind > 10) c.Late++;
            }
        }
    }
}
