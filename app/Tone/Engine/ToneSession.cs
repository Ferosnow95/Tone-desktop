using System.Collections.Concurrent;
using System.Diagnostics;
using Tone.Core;

namespace Tone.Engine;

/// <summary>Everything the interface shows about the running sound; a new one is made about 20 times a second.</summary>
public sealed record SessionState(
    RouteInfo Route, Profile Profile, ChainInfo Chain, MeterSnapshot Meters, float LimiterReductionDb,
    DoseSnapshot Dose, float SafetyDba, float SafetyReductionDb, float[] Spectrum,
    IReadOnlyList<PipelineStages.Stage> Stages, string? SessionNote, string? ConvolverError, string? Failed);

/// <summary>
/// The running sound of one output: owns <see cref="EngineControl"/> and the one thread that talks to the chain.
/// Every public method may be called from any thread; events are raised on the control thread. Effect states are in
/// <see cref="FxStatus"/>, the event log in <see cref="ReassertLog"/>.
/// </summary>
public sealed class ToneSession : IDisposable
{
    private const int DebounceMs = 30, TickMs = 50, VolumeMs = 200, SaveMs = 500, Fft = 4096;
    private const float Silence = 1e-5f;

    private readonly NativeChain _chain;
    private readonly ProfileStore _store;
    private readonly FxRepo _repo;
    private readonly FxStatusStore _status;
    private readonly EngineControl _engine;
    /// <summary>The volume of the output that plays: step, number of steps, and dB (0 or below, NaN unknown).</summary>
    private readonly Func<RouteInfo, (int Index, int Max, float Db)> _volume;

    private readonly BlockingCollection<Action> _queue = [];
    private readonly Thread _thread;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly MeterMath _meters = new();
    private readonly SpectrumFft _fft = new(Fft);
    private readonly float[] _tap = new float[Fft * 2], _mono = new float[Fft], _peaks = new float[6];

    private RouteInfo _route = RouteInfo.Unknown;
    private DeviceClass _cls = DeviceClass.Speaker;
    private Profile _profile = WindowsStart.Profile;
    private long? _applyAt, _saveAt;
    private long _tickAt, _volumeAt, _doseAt = -1, _signalAt = long.MinValue / 2;
    private bool _power = true, _stop, _hasOutput, _checking;

    public event Action<SessionState>? Updated;
    /// <summary>80 or 100 per cent of the weekly sound allowance has been passed.</summary>
    public event Action<int>? DoseReminder;

    public SessionState? State { get; private set; }
    /// <summary>The spectrum is only worked out while something shows it.</summary>
    public volatile bool SpectrumWanted;

    public ToneSession(NativeChain chain, ProfileStore store, FxRepo repo, Convolvers convolvers, string assets,
        Func<RouteInfo, (int Index, int Max, float Db)> volume, FxStatusStore? status = null)
    {
        _chain = chain; _store = store; _repo = repo; _volume = volume;
        _status = status ?? FxStatus.Shared;
        _engine = new EngineControl(chain, convolvers, assets, _status);
        _store.Changed += Reload;
        _repo.Changed += Reload;
        _thread = new Thread(Run) { IsBackground = true, Name = "tone-control" };
        _thread.Start();
    }

    /// <summary>The output that plays now; its stored profile is loaded and applied.</summary>
    public void SetOutput(RouteInfo route) => Post(() =>
    {
        Save();
        if (_hasOutput && route.Key != _route.Key) _meters.Reset();
        _route = route;
        _hasOutput = true;
        Load();
        _applyAt = _clock.ElapsedMilliseconds;
    });

    /// <summary>An edit of the playing output's profile: applied within about 30 ms, saved shortly after.</summary>
    public void SetProfile(Profile p) => Post(() =>
    {
        _profile = p;
        _applyAt ??= _clock.ElapsedMilliseconds + DebounceMs;
        _saveAt = _clock.ElapsedMilliseconds + SaveMs;
    });

    /// <summary>Something stored changed (assignments, scripts, hearing results, links).</summary>
    public void Reload() => Post(() =>
    {
        if (!_hasOutput) return;
        // an edit that is not saved yet wins over what is stored
        if (_saveAt == null) Load(); else _cls = _store.ClassOverride(_route.Key) ?? _route.Cls;
        _applyAt ??= _clock.ElapsedMilliseconds;
    });

    public void SetPower(bool on) => Post(() => _power = on);
    public void Compare(bool on) => Post(() => _engine.Compare(on));
    public void ResetMeters() => Post(_meters.Reset);

    private void Load()
    {
        _cls = _store.ClassOverride(_route.Key) ?? _route.Cls;
        _profile = _store.Load(_route.Key, _cls);
    }

    private void Save()
    {
        if (_saveAt == null || !_hasOutput) return;
        _saveAt = null;
        // saving reports a change, which would only load what is already running
        _store.Changed -= Reload;
        try { _store.Save(_route.Key, _profile); }
        finally { _store.Changed += Reload; }
    }

    private void Post(Action a)
    {
        try { _queue.Add(a); }
        catch (InvalidOperationException) { }
    }

    private void Run()
    {
        while (!_stop)
        {
            var now = _clock.ElapsedMilliseconds;
            var next = Math.Min(_tickAt, _applyAt ?? long.MaxValue);
            try
            {
                if (_queue.TryTake(out var a, (int)Math.Clamp(next - now, 0, TickMs))) a();
                now = _clock.ElapsedMilliseconds;
                if (_applyAt <= now) { _applyAt = null; if (!_checking) Apply(); }
                if (_saveAt <= now) Save();
                if (now >= _tickAt) { _tickAt = now + TickMs; Tick(now); }
            }
            catch (Exception e)
            {
                ReassertLog.Add("error", null, null, "control thread", e.Message);
                Thread.Sleep(TickMs);
            }
        }
    }

    private void Apply()
    {
        if (!_hasOutput) return;
        var p = _profile; var route = _route; var cls = _cls;
        var autoEq = _store.AutoEqFor(route)?.Profile;
        var ddc = _store.DdcFor(route)?.Data;
        var env = new FxEnv(autoEq, ddc, _repo.HearingFor(route.Key),
            p.Fx.LiveProg.Slots().Values.Distinct().Select(id => (id, text: _repo.ScriptText(id))).Where(x => x.text != null)
                .ToDictionary(x => x.id, x => x.text!),
            cls == DeviceClass.Speaker);
        _engine.Apply(fs => CapturePlan.Build(p, EffectPlan.Build(p, cls: cls, routeKey: route.Key, autoEq: autoEq, ddc: ddc, additive: true), env, fs, _status));
    }

    private void Tick(long now)
    {
        if (!_checking) _engine.Poll(); else _engine.CheckOutput();
        var info = _chain.Read();
        if (now >= _volumeAt)
        {
            _volumeAt = now + VolumeMs;
            var (index, max, db) = _volume(_route);
            var (loud, safe) = VolumeMath.Attenuation(index, max, db);
            _engine.SetVolume(loud, safe);
        }

        var reduction = _chain.LimiterGainReductionDb();
        if (_chain.TakePeaks(_peaks))
        {
            float[] input = [_peaks[0], _peaks[1]], pre = [_peaks[2], _peaks[3]], output = [_peaks[4], _peaks[5]];
            // what the final clamp had to cut lights the clip light too: the session effects come after the limiter
            for (var c = 0; c < 2; c++) if (output[c] >= 1f) pre[c] = Math.Max(pre[c], output[c]);
            if (Math.Max(input[0], input[1]) > Silence) _signalAt = now;
            var meters = _meters.Update(now, input, pre, output, reduction, info.MissedBlocks);
            Dose(now);
            var (dba, safetyReduction) = _engine.SafetyLevel();
            var p = _profile;
            var stages = PipelineStages.Build(p, _power, true, _store.AutoEqFor(_route) != null && _cls == DeviceClass.Headphones,
                _store.DdcFor(_route)?.Data ?? p.Tone.Ddc, _repo.HearingFor(_route.Key) != null, _cls == DeviceClass.Speaker, additive: true);
            State = new SessionState(_route with { Cls = _cls }, p, info, meters, reduction, _repo.Dose, dba, safetyReduction,
                SpectrumWanted ? Bands(info.Rate) : [], stages, _engine.SessionNote, _engine.ConvolverError, _engine.Failed);
            Updated?.Invoke(State);
        }
    }

    private float[] Bands(int rate)
    {
        var bands = new float[SpectrumBands.Count];
        // the tap keeps the last audio that went through, which is no longer what is heard once it stops
        if (_clock.ElapsedMilliseconds - _signalAt > 300 || _chain.ReadTap(_tap) < Fft) return bands;
        for (var i = 0; i < Fft; i++) _mono[i] = (_tap[2 * i] + _tap[2 * i + 1]) * .5f;
        SpectrumBands.Map(_fft.Analyze(_mono), rate / (float)Fft, bands);
        return bands;
    }

    /// <summary>The listening log, once a second while ear safety is on.</summary>
    private void Dose(long now)
    {
        var safety = _engine.Applied?.Fx.Safety;
        if (safety == null) { _doseAt = -1; return; }
        if (_doseAt < 0) { _doseAt = now; return; }
        var dt = (now - _doseAt) / 1000.0;
        if (dt < 1.0) return;
        _doseAt = now;
        var (dba, reduction) = _engine.SafetyLevel();
        var heard = !safety.Paused && _power && now - _signalAt < 1000;
        var snapshot = _repo.Record(heard ? dt : 0.0, dba, reduction);
        if (_profile.Fx.EarSafety.Mode != SafetyMode.Monitor && _repo.Reminder(snapshot) is { } percent) DoseReminder?.Invoke(percent);
    }

    /// <summary>
    /// Sweeps each effect while audio plays: without it, then at its maximum, comparing level and brightness of the
    /// output. The profile is put back afterwards.
    /// </summary>
    public async Task<IReadOnlyList<SelfCheckResult>> SelfCheck(Action<string>? progress = null, int settleMs = 500, int measureMs = 1500)
    {
        var flat = new ToneConfig { Shape = EqShape.Flat, Base = EqShape.Flat, Gains = EqMath.ShapeGains(EqShape.Flat, 0), Bass = 0, Loudness = 0, Limiter = false };
        var bare = new Profile { Tone = flat, Switches = new Switches(Space: false, Tone: false) };
        var room = RoomPreset.Cathedral.Controls() with { Wet = 1f };
        (string Name, Profile Max, string Note)[] tests =
        [
            ("Reverb", bare with { Space = bare.Space with { Controls = room, Amount = 100 }, Switches = new Switches(Tone: false, Virtualizer: false) }, ""),
            ("Virtualizer", bare with { Space = bare.Space with { VirtMode = VirtMode.Headphones, VirtStrength = 1f, Amount = 100 }, Switches = new Switches(Tone: false, Reverb: false) },
                "the measurement is a mono mix, so widening barely shows as a level change"),
            ("Equalizer", bare with { Tone = flat with { Shape = EqShape.V, Gains = EqMath.ShapeGains(EqShape.V, 100), Bass = 100 }, Switches = new Switches(Space: false) },
                "V shape at 100 % and full bass, limiter off"),
            ("Loudness", bare with { Tone = flat with { Loudness = 100 }, Switches = new Switches(Space: false) }, ""),
        ];
        var results = new List<SelfCheckResult>();
        Task On(Action a)
        {
            var done = new TaskCompletionSource();
            Post(() => { try { a(); done.SetResult(); } catch (Exception e) { done.SetException(e); } });
            return done.Task;
        }
        void Use(Profile p) => _engine.Apply(fs => CapturePlan.Build(p, EffectPlan.Build(p, additive: true), new FxEnv(), fs, _status));
        async Task<(double Db, double Hz, int Count)?> Measure()
        {
            await Task.Delay(settleMs).ConfigureAwait(false);
            double db = 0, hz = 0;
            var n = 0;
            for (var t = 0; t < measureMs; t += 100)
            {
                await Task.Delay(100).ConfigureAwait(false);
                await On(() => { if (Level() is { } l) { db += l.Db; hz += l.Hz; n++; } }).ConfigureAwait(false);
            }
            return n == 0 ? null : (db / n, hz / n, n);
        }
        await On(() => _checking = true).ConfigureAwait(false);
        try
        {
            foreach (var (name, max, note) in tests)
            {
                progress?.Invoke($"Running: {name}, bypass");
                await On(() => Use(bare)).ConfigureAwait(false);
                var before = await Measure().ConfigureAwait(false);
                progress?.Invoke($"Running: {name}, maximum");
                await On(() => Use(max)).ConfigureAwait(false);
                var after = await Measure().ConfigureAwait(false);
                var r = new SelfCheckResult(name, before?.Db, after?.Db, before?.Hz, after?.Hz, Math.Min(before?.Count ?? 0, after?.Count ?? 0),
                    before == null || after == null ? "no signal (nothing is playing)" : note);
                results.Add(r);
                ReassertLog.Add("selfcheck", null, null, $"{name}: {(r.DeltaDb is { } d ? $"{d:+0.0;-0.0} dB" : "no signal")}{(r.DeltaHz is { } h ? $", {h:+0;-0} Hz" : "")}");
            }
            progress?.Invoke("Done");
        }
        finally
        {
            await On(() => { _checking = false; _applyAt = _clock.ElapsedMilliseconds; }).ConfigureAwait(false);
        }
        return results;
    }

    /// <summary>Level in dBFS and spectral centroid of the latest output; null in silence.</summary>
    private (double Db, double Hz)? Level()
    {
        var info = _chain.Read();
        if (_clock.ElapsedMilliseconds - _signalAt > 300 || _chain.ReadTap(_tap) < Fft) return null;
        double sum = 0;
        for (var i = 0; i < Fft; i++) { _mono[i] = (_tap[2 * i] + _tap[2 * i + 1]) * .5f; sum += (double)_mono[i] * _mono[i]; }
        var rms = Math.Sqrt(sum / Fft);
        if (rms < 1e-3) return null;
        var magnitudes = _fft.Analyze(_mono);
        double num = 0, den = 0;
        for (var k = 1; k < magnitudes.Length; k++) { num += magnitudes[k] * (double)k * info.Rate / Fft; den += magnitudes[k]; }
        return (20 * Math.Log10(rms), den > 0 ? num / den : 0);
    }

    public void Dispose()
    {
        if (_stop) return;
        _store.Changed -= Reload;
        _repo.Changed -= Reload;
        Post(() => { Save(); _repo.SaveDose(); _stop = true; });
        _queue.CompleteAdding();
        _thread.Join(2000);
    }
}
