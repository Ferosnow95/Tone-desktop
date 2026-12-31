namespace Tone.Core;

/// <summary>
/// The control side of the engine: compares each new plan with what the engine already has and sends only the difference.
/// Slow changes (script, convolver, crossfeed and the like) happen while the chain plays the unprocessed signal.
/// All calls belong to one control thread.
/// </summary>
public sealed class EngineControl(INativeChain chain, Convolvers convolvers, string assets, FxStatusStore? status = null)
{
    private const int GateTimeoutMs = 300;
    /// <summary>Depth surround's slot and the user's three.</summary>
    private const int Slots = 1 + LiveProgConfig.MaxStack;

    private readonly FxStatusStore _status = status ?? FxStatus.Shared;
    private Func<double, CapturePlan>? _source;
    private CapturePlan? _applied;
    private int _generation = int.MinValue;
    private bool _hrtfLoaded;
    private (ReverbParams? Reverb, int Virtualizer, SessionDynamics? Dynamics) _session;
    private (double Loudness, double Safety)? _volume, _sentVolume;

    public CapturePlan? Applied => _applied;
    public string? ConvolverError { get; private set; }
    /// <summary>Why a wanted session effect is not running, null when all that are wanted run.</summary>
    public string? SessionNote { get; private set; }
    /// <summary>Set once the engine produced invalid audio that no script explains.</summary>
    public string? Failed { get; private set; }

    public void Apply(Profile p, FxEnv env, DeviceClass cls = DeviceClass.Headphones, bool additive = false) =>
        Apply(fs => CapturePlan.Build(p, EffectPlan.Build(p, cls: cls, autoEq: env.AutoEq, ddc: env.Ddc, additive: additive), env, fs, _status));

    /// <summary>plan builds the settings for a sample rate; it is kept and used again when the engine is rebuilt.</summary>
    public void Apply(Func<double, CapturePlan> plan)
    {
        _source = plan;
        var s = chain.Status();
        if (s.Generation != _generation)
        {
            _generation = s.Generation;
            _applied = null; _sentVolume = null; _hrtfLoaded = false; _session = default; Failed = null;
        }
        var next = plan(s.SampleRate);
        chain.SetGain(next.GainLeftDb, next.GainRightDb);
        if (!s.Ready) return;
        Send(_applied, next, s.SampleRate);
        _applied = next;
        SendSession(next.Session);
        SendVolume();
    }

    /// <summary>Call regularly: re-applies after a rebuild and reports what the engine switched off.</summary>
    public void Poll()
    {
        var s = chain.Status();
        if (_source != null && (s.Generation != _generation || (_applied == null && s.Ready))) Apply(_source);
        CheckOutput();
    }

    private void Send(CapturePlan? old, CapturePlan plan, int rate)
    {
        if (old == null || old.GraphicEq != plan.GraphicEq) chain.SetGraphicEq(plan.GraphicEq != null, plan.GraphicEq ?? "GraphicEQ: ");
        if (old == null || old.PostGainDb != plan.PostGainDb) chain.SetPostGain(plan.PostGainDb);
        if (old == null || old.TruePeak != plan.TruePeak) chain.SetLimiterTruePeak(plan.TruePeak);
        if (old == null || old.LimiterThresholdDb != plan.LimiterThresholdDb || old.LimiterReleaseMs != plan.LimiterReleaseMs)
            chain.SetLimiter(plan.LimiterThresholdDb, plan.LimiterReleaseMs);
        if (old == null || old.Widen != plan.Widen) chain.SetStereoEnhancement(plan.Widen != null, plan.Widen ?? 0);
        if (NeedsFade(old?.Fx, plan.Fx)) Gated(() => SendFx(old?.Fx, plan.Fx));
        // a change of settings alone is taken over directly
        else if (!plan.Fx.Equals(old?.Fx)) SendFx(old?.Fx, plan.Fx);
        // one engine reverb: the chosen studio preset, else the stand-in for the adjustable reverb
        var reverb = plan.Fx.ReverbPreset ?? plan.NativeReverb;
        var before = old == null ? null : old.Fx.ReverbPreset ?? old.NativeReverb;
        if (reverb != before) Gated(() =>
        {
            var ok = chain.SetReverb(reverb != null, reverb ?? 0);
            _status.Set(FxId.EngineReverb, !ok ? new FxState.Failed("the engine refused the reverb preset") : reverb != null ? FxState.Ok : null);
        });
        if (old?.CrossfeedMode != plan.CrossfeedMode) Gated(() => Crossfeed(plan.CrossfeedMode));
        if (old == null || old.ConvolverFile != plan.ConvolverFile ||
            (plan.ConvolverFile != null && (old.Fx.IrMode != plan.Fx.IrMode || old.Fx.IrNormalise != plan.Fx.IrNormalise)))
        {
            void Load() => Convolver(plan.ConvolverFile, plan.Fx.IrMode, plan.Fx.IrNormalise, rate);
            // a new engine has nothing to fade away from when no file is chosen
            if (old == null && plan.ConvolverFile == null) Load(); else Gated(Load);
            _status.Set(FxId.Convolver, ConvolverError != null ? new FxState.Failed(ConvolverError) : plan.ConvolverFile != null ? FxState.Ok : null);
            if (plan.ConvolverFile != null)
                ReassertLog.Add("capture", null, null, ConvolverError != null ? $"convolver failed: {ConvolverError}" : "convolver loaded", plan.ConvolverFile);
        }
    }

    /// <summary>Reverb, virtualizer and dynamics, as SessionChain.kt writes them. Each has its own fade.</summary>
    private void SendSession(EffectPlan? plan)
    {
        var reverb = plan?.Reverb;
        // Android's virtualizer only works on headphones: a speaker is left as it is
        var virtualizer = plan?.Virt is { Binaural: true } v ? v.Strength : 0;
        var dynamics = plan == null ? null : SessionDynamics.From(plan);
        var note = plan?.Virt is { Binaural: false } ? "the virtualizer works on headphones only" : null;
        var refused = false;
        if (!Equals(reverb, _session.Reverb)) refused |= !chain.SetSessionReverb(reverb) && reverb != null;
        if (virtualizer != _session.Virtualizer) refused |= !chain.SetSessionVirtualizer(virtualizer) && virtualizer != 0;
        if (!Equals(dynamics, _session.Dynamics)) refused |= !chain.SetSessionDynamics(dynamics) && dynamics != null;
        _session = (reverb, virtualizer, dynamics);
        if (refused) note = "reverb, virtualizer and dynamics are not available at this sample rate";
        if (note != SessionNote && note != null) ReassertLog.Add("effect", null, null, note);
        SessionNote = note;
    }

    private void Gated(Action block)
    {
        chain.Gate(true, GateTimeoutMs);
        try { block(); }
        finally { chain.Gate(false, 0); }
    }

    /// <summary>Whether going from old to now switches or reloads something big enough to need a fade.</summary>
    public static bool NeedsFade(FxPlan? old, FxPlan now)
    {
        if (old == null) return false;
        return old.Ddc != now.Ddc || !old.Scripts.Equals(now.Scripts) ||
            (old.Compander == null) != (now.Compander == null) || old.Compander?.Granularity != now.Compander?.Granularity ||
            old.Compander?.Resolution != now.Compander?.Resolution || old.Compander?.TimeConstant != now.Compander?.TimeConstant ||
            (old.Tube == null) != (now.Tube == null) || (old.VirtualBass == null) != (now.VirtualBass == null) ||
            (old.Loudness == null) != (now.Loudness == null) || (old.Safety == null) != (now.Safety == null);
    }

    private void SendFx(FxPlan? old, FxPlan now)
    {
        if (old == null || old.Hearing != now.Hearing)
            _status.Set(FxId.Hearing, now.Hearing ? FxState.Ok : now.Notes.GetValueOrDefault(FxId.Hearing));
        if (old == null || !old.Left.Equals(now.Left) || !old.Right.Equals(now.Right)) chain.SetFilters(now.Left, now.Right);

        void Change<T>(FxId id, Func<FxPlan, T> get, Func<T, bool> call)
        {
            var v = get(now);
            if (old != null && EqualityComparer<T>.Default.Equals(get(old), v)) return;
            var note = now.Notes.GetValueOrDefault(id);
            // a new engine has everything off already
            if (old == null && v == null) { _status.Set(id, note); return; }
            FxState? state;
            try { state = !call(v) ? new FxState.Failed("the engine refused these settings") : v == null ? note : FxState.Ok; }
            catch (Exception e) { state = new FxState.Unavailable(e.Message); }
            _status.Set(id, state);
        }

        Change(FxId.Ddc, x => x.Ddc, text =>
        {
            var ok = chain.SetVdc(text != null, text ?? "");
            if (!ok && text != null) _status.Block(FxId.Ddc, text.GetHashCode(), "the engine could not load this .vdc file");
            return ok;
        });
        Change(FxId.Compander, x => x.Compander, c =>
        {
            var bands = Enumerable.Range(0, 14).Select(i => c == null ? 0.0 : i < 7 ? c.Freqs[i] : c.Gains[i - 7]).ToArray();
            return chain.SetCompander(c != null, c?.TimeConstant ?? 0.22f, c?.Granularity ?? 2, c?.Resolution ?? 0, bands);
        });
        Change(FxId.Tube, x => x.Tube, db => chain.SetVacuumTube(db != null, db ?? 0f));
        Change(FxId.VirtualBass, x => x.VirtualBass, v => chain.SetVirtualBass(v != null, v?.Strength ?? 0f, v?.CutoffHz ?? 85f));
        Change(FxId.DynLoudness, x => x.Loudness, l => chain.SetDynamicLoudness(l != null, l?.ReferenceDb ?? 80.0, l?.Strength ?? 0.0));
        Change(FxId.EarSafety, x => x.Safety, s =>
        {
            var ok = chain.SetEarSafety(s != null, s?.AutoGuard ?? false, s?.SpikeGuard ?? false, s?.MaxSplDb ?? 100.0, s?.CeilingDba ?? 82.0);
            chain.SetEarSafetySpeakerPaused(s?.Paused ?? false);
            return ok;
        });
        SendScripts(old, now);
        foreach (var (id, note) in now.Notes) _status.Set(id, note);
        if (old != null)
            foreach (var (id, note) in old.Notes)
                if (!now.Notes.ContainsKey(id) && _status.Flow.GetValueOrDefault(id) == note) _status.Set(id, null);
        _status.Set(FxId.Parametric, now.Parametric ? FxState.Ok : null);
    }

    /// <summary>Only the slots whose script changed are sent again, so the others keep running as they were.</summary>
    private void SendScripts(FxPlan? old, FxPlan now)
    {
        for (var slot = 0; slot < Slots; slot++)
        {
            var s = now.Scripts.GetValueOrDefault(slot);
            // a new engine has every slot empty already
            if (old?.Scripts.GetValueOrDefault(slot) == s) continue;
            try
            {
                if (s == null) chain.SetLiveprog(slot, false, "", "");
                else Script(slot, s);
            }
            catch (Exception e) { if (s != null) _status.SetScript(s.Id, new FxState.Unavailable(e.Message)); }
        }
        var running = now.Scripts.Values.Select(x => x.Id).ToHashSet();
        // one that did not compile keeps reporting why
        foreach (var id in _status.Scripts.Keys.Where(id => !running.Contains(id) && !now.ScriptNotes.ContainsKey(id)).ToList())
            _status.SetScript(id, null);
        foreach (var (id, note) in now.ScriptNotes) _status.SetScript(id, note);
    }

    private void Script(int slot, ScriptPlan s)
    {
        var r = chain.SetLiveprog(slot, true, s.Id, s.Text);
        if (r.Sent && r.Code > 0) { _status.SetScript(s.Id, FxState.Ok); return; }
        chain.SetLiveprog(slot, false, "", "");
        var why = string.IsNullOrEmpty(r.Message) ? ScriptError(r.Code) : r.Message;
        _status.BlockScript(s.Id, s.Text.GetHashCode(), why);
        _status.SetScript(s.Id, new FxState.Failed(why));
    }

    public static string ScriptError(int code) => code switch
    {
        0 => "the script has no @init section",
        -2 => "the script has no @sample section",
        -1 => "syntax error",
        _ => $"the script could not be loaded (code {code})",
    };

    /// <summary>Reports and blocks each script the engine switched off for giving invalid samples.</summary>
    public void CheckScripts()
    {
        if (_applied == null) return;
        foreach (var (slot, s) in _applied.Fx.Scripts)
        {
            if (!chain.TakeLiveprogInvalid(slot)) continue;
            const string why = "the script produced invalid audio and was switched off";
            _status.BlockScript(s.Id, s.Text.GetHashCode(), why);
            _status.SetScript(s.Id, new FxState.Failed(why));
        }
    }

    /// <summary>A script giving invalid samples is switched off inside the engine; anything else doing so means it failed.</summary>
    public void CheckOutput()
    {
        CheckScripts();
        if (!chain.Status().Invalid || Failed != null) return;
        Failed = "the engine produced invalid audio";
        _status.Set(FxId.Engine, new FxState.Failed(Failed));
    }

    /// <summary>Output volume below full scale, as positive dB, for the loudness curve and the level estimate.</summary>
    public void SetVolume(double loudnessDb, double safetyDb)
    {
        _volume = (loudnessDb, safetyDb);
        if (_applied != null) SendVolume();
    }

    private void SendVolume()
    {
        if (_volume is not { } v || v == _sentVolume) return;
        _sentVolume = v;
        chain.SetDynamicLoudnessVolumeAttenuation(v.Loudness);
        chain.SetEarSafetyVolume(-v.Safety);
    }

    /// <summary>Estimated level in dBA and the guard's gain reduction, 0 when ear safety is off.</summary>
    public (float Dba, float ReductionDb) SafetyLevel() =>
        _applied?.Fx.Safety == null ? (0f, 0f) : (chain.EarSafetyEstimatedDba(), chain.EarSafetyReductionDb());

    public void Compare(bool on) => chain.Compare(on);

    private void Crossfeed(int? mode)
    {
        if (mode >= 2 && !_hrtfLoaded)
        {
            try
            {
                _hrtfLoaded = chain.LoadHrtfBlobs(File.ReadAllBytes(Path.Combine(assets, "hrtf_short.flac")), File.ReadAllBytes(Path.Combine(assets, "hrtf_long.flac")));
            }
            catch (IOException) { _hrtfLoaded = false; }
        }
        chain.SetCrossfeed(mode != null, mode ?? 0, 0, 0);
    }

    private void Convolver(string? id, IrMode mode, bool normalise, int rate)
    {
        ConvolverError = null;
        void Off() => chain.SetConvolver(false, [], 0, 0);
        if (id == null) { Off(); return; }
        var file = convolvers.FilePath(id);
        if (file == null) { ConvolverError = "impulse response is missing"; Off(); return; }
        var ir = chain.ReadImpulseResponse(file, rate, (int)mode, [-80, -100, 0, 0, 0, 0]);
        if (ir == null || ir.Frames <= 0) { ConvolverError = "impulse response could not be read"; Off(); return; }
        if (normalise) IrNorm.Normalise(ir.Samples, ir.Channels, ir.Frames);
        if (!chain.SetConvolver(true, ir.Samples, ir.Channels, ir.Frames)) ConvolverError = "impulse response was rejected";
    }
}
