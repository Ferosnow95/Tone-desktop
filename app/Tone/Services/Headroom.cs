using Microsoft.UI.Dispatching;
using Tone.Audio;
using Tone.Diagnostics;
using Tone.Engine;

namespace Tone.Services;

public sealed record ClipEvent(DateTime Time, string Output, string Band, float PeakDb, string Action);

/// <summary>
/// Watches the playing output's peak meter. When the signal reaches the ceiling it logs a clip and, with
/// auto-headroom on, trims the engine's output gain; after a quiet spell it gives the gain back slowly.
/// </summary>
public static class Headroom
{
    private static readonly string[] BandNames = ["31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"];
    private static DispatcherQueueTimer? s_timer;
    private static DateTime s_lastClip = DateTime.MinValue;
    private static DateTime s_lastRecover = DateTime.MinValue;

    public static float PeakLeft { get; private set; }
    public static float PeakRight { get; private set; }
    public static float HoldDb { get; private set; } = -96;
    public static float TruePeakDb { get; private set; } = -96;
    public static float LufsMomentary { get; private set; } = -70;
    public static float LufsShort { get; private set; } = -70;
    public static float LimiterReductionDb { get; private set; }
    public static float TrimDb { get; private set; }
    public static List<ClipEvent> Log { get; } = [];

    public static event Action? Updated;

    public static void Start(DispatcherQueue queue)
    {
        s_timer ??= queue.CreateTimer();
        s_timer.Interval = TimeSpan.FromMilliseconds(50);
        s_timer.Tick += (_, _) => Tick();
        s_timer.Start();
    }

    private static float ToDb(float v) => v <= 0.0000158f ? -96f : 20f * MathF.Log10(v);

    private static void Tick()
    {
        var active = OutputState.Active;
        if (active == null || !ToneEngine.IsAvailable)
        {
            PeakLeft = PeakRight = 0;
            Updated?.Invoke();
            return;
        }
        float l, r;
        bool engineClip = false;
        if (ToneEngine.TryGetMeters(out var m))
        {
            // Engine meters see the signal after Tone's whole chain, before the device mixer.
            l = m.PeakLeft;
            r = m.PeakRight;
            TruePeakDb = Math.Max(m.TruePeakDb, TruePeakDb - 0.3f);
            LufsMomentary = m.LufsMomentary;
            LufsShort = m.LufsShort;
            LimiterReductionDb = m.GainReductionDb;
            engineClip = m.ClippedSamples > 0 || m.GainReductionDb > 3f;
        }
        else
        {
            (l, r) = CoreAudio.GetPeaks(active.Id);
        }
        PeakLeft = l;
        PeakRight = r;
        float peakDb = engineClip ? 0f : ToDb(Math.Max(l, r));
        HoldDb = Math.Max(peakDb, HoldDb - 0.3f);

        var s = Settings.Current;
        var now = DateTime.Now;
        if (peakDb >= s.LimiterCeiling && (now - s_lastClip).TotalMilliseconds > 250)
        {
            s_lastClip = now;
            string action = "logged";
            if (s.AutoHeadroom && TrimDb > -12f)
            {
                SetTrim(TrimDb - 1f);
                action = $"trimmed 1 dB (now {TrimDb:0.0} dB)";
            }
            Log.Insert(0, new ClipEvent(now, OutputState.ShortName(active), LoudestBand(), peakDb, action));
            if (Log.Count > 200)
            {
                Log.RemoveAt(Log.Count - 1);
            }
        }
        else if (s.AutoHeadroom && TrimDb < 0f)
        {
            double quiet = s.LearningSpeed switch { 0 => 20, 2 => 3, _ => 8 };
            if ((now - s_lastClip).TotalSeconds > quiet && (now - s_lastRecover).TotalSeconds > quiet / 4)
            {
                s_lastRecover = now;
                SetTrim(Math.Min(0f, TrimDb + 0.5f));
            }
        }
        Updated?.Invoke();
    }

    private static string LoudestBand()
    {
        Span<float> v = stackalloc float[ToneEngine.SpectrumBands];
        if (!ToneEngine.TryGetSpectrum(v))
        {
            return "";
        }
        int best = 0;
        for (int i = 1; i < v.Length; i++)
        {
            if (v[i] > v[best])
            {
                best = i;
            }
        }
        return best < BandNames.Length ? BandNames[best] + " Hz" : "";
    }

    public static void SetTrim(float db)
    {
        TrimDb = Math.Clamp(db, -12f, 0f);
        try
        {
            ToneEngine.SetMasterGain(TrimDb + OutputState.PreampDb);
        }
        catch (ToneEngineException ex)
        {
            Diagnostics.Log.Error("Set trim", ex);
        }
    }

    public static void Reset()
    {
        Log.Clear();
        HoldDb = -96;
        SetTrim(0);
        Updated?.Invoke();
    }
}
