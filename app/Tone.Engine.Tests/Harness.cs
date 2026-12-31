using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>The real chain without a device: the same calls the app makes, with audio pushed through by hand.</summary>
internal sealed unsafe partial class Harness
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Meters
    {
        public float PeakLeft, PeakRight, TruePeakDb, LufsMomentary, LufsShort;
        public int Clipped;
        public float GainReductionDb;
    }

    [LibraryImport("ToneEngine")] private static partial int tone_chain_test_create();
    [LibraryImport("ToneEngine")] private static partial int tone_chain_test_process(float* samples, int frames, int channels, int rate);
    [LibraryImport("ToneEngine")] public static partial int tone_get_meters(out Meters meters);

    private const int Chunk = 512;

    public readonly NativeChain Chain = new();
    public readonly FxStatusStore Status = new();
    public readonly string Assets = Path.Combine(AppContext.BaseDirectory, "Assets", "Sound");
    public readonly string Folder = Directory.CreateTempSubdirectory("tone-engine-tests").FullName;
    public readonly Convolvers Impulses;
    public readonly FxRepo Repo;
    public readonly EngineControl Control;
    public int Rate = 48000;

    public Harness()
    {
        if (tone_chain_test_create() != 0) throw new InvalidOperationException("the chain could not be made");
        Impulses = new Convolvers(Folder, Assets);
        Repo = new FxRepo(Folder, Assets, Status);
        Control = new EngineControl(Chain, Impulses, Assets, Status);
        SwitchRate(48000);
    }

    /// <summary>Runs audio through the chain and returns what comes out.</summary>
    public float[] Process(float[] stereo)
    {
        var data = (float[])stereo.Clone();
        fixed (float* p = data)
            for (var at = 0; at < data.Length / 2; at += Chunk)
                if (tone_chain_test_process(p + at * 2, Math.Min(Chunk, data.Length / 2 - at), 2, Rate) != 0)
                    throw new InvalidOperationException("the chain refused the audio");
        return data;
    }

    /// <summary>Has the chain build an engine at this rate and waits for it.</summary>
    public void SwitchRate(int rate)
    {
        Rate = rate;
        Process(new float[Chunk * 4]);
        var clock = Stopwatch.StartNew();
        while (!(Chain.Status() is { Ready: true } s && s.SampleRate == rate))
        {
            if (clock.ElapsedMilliseconds > 10_000) throw new InvalidOperationException($"no engine at {rate} Hz: {Chain.Read()}");
            Thread.Sleep(5);
        }
    }

    public void Apply(Profile p, FxEnv env, DeviceClass cls = DeviceClass.Headphones)
    {
        var scripts = p.Fx.LiveProg.Slots().Values.Distinct().ToDictionary(id => id, id => Repo.ScriptText(id)!);
        env = env with { Scripts = scripts };
        Control.Apply(fs => CapturePlan.Build(p, EffectPlan.Build(p, cls: cls, autoEq: env.AutoEq, ddc: env.Ddc, additive: true), env, fs, Status));
    }

    /// <summary>Noise and tones in bursts of different levels, partly different left and right, with a little offset.</summary>
    public static float[] Stimulus(int rate, double seconds, float peak)
    {
        var frames = (int)(rate * seconds) / Chunk * Chunk;
        var s = new float[frames * 2];
        var random = new Random(7);
        double low0 = 0, low1 = 0;
        double[] levels = [1.0, .25, .7, .08, .9, .4];
        for (var i = 0; i < frames; i++)
        {
            var t = i / (double)rate;
            var level = levels[(int)(t / .25) % levels.Length];
            var common = random.NextDouble() - .5;
            double l = random.NextDouble() - .5, r = random.NextDouble() - .5;
            low0 += (common + l * .7 - low0) * .15;
            low1 += (common + r * .7 - low1) * .15;
            var tones = .12 * Math.Sin(2 * Math.PI * 55 * t) + .08 * Math.Sin(2 * Math.PI * 110 * t) + .1 * Math.Sin(2 * Math.PI * 1000 * t);
            s[2 * i] = (float)(level * (low0 * .8 + l * .08 + tones + .08 * Math.Sin(2 * Math.PI * 6000 * t)));
            s[2 * i + 1] = (float)(level * (low1 * .8 + r * .08 + tones + .05 * Math.Sin(2 * Math.PI * 3000 * t)));
        }
        var max = s.Max(Math.Abs);
        for (var i = 0; i < s.Length; i++) s[i] = s[i] * peak / max + .01f * peak;
        return s;
    }

    /// <summary>
    /// How far b is from a, in dB of a's level, at the delay that fits best: a delay alone counts as no change.
    /// </summary>
    public static double Difference(float[] a, float[] b)
    {
        const int window = 24000, start = 8000, lags = 4000;
        int n = Math.Min(window, a.Length / 2 - start - lags);
        double reference = 0;
        for (var i = 0; i < n * 2; i++) reference += (double)a[start * 2 + i] * a[start * 2 + i];
        var best = double.MaxValue;
        for (var lag = -64; lag <= lags; lag++)
        {
            double sum = 0;
            for (var i = 0; i < n * 2 && sum < best; i++)
            {
                double d = b[(start + lag) * 2 + i] - a[start * 2 + i];
                sum += d * d;
            }
            best = Math.Min(best, sum);
        }
        // a longer second stretch at that delay would tell nothing more
        return 10 * Math.Log10(best / reference + 1e-20);
    }
}
