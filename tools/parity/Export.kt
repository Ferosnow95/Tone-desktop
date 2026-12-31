package app.spaceeq.core

import android.view.KeyEvent
import app.spaceeq.capture.*
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.zip.GZIPOutputStream
import kotlin.random.Random

private val rnd = Random(20260101)
private fun f(a: Float, b: Float) = a + (b - a) * rnd.nextFloat()
private fun i(a: Int, b: Int) = rnd.nextInt(a, b + 1)
private fun chance(p: Double = .5) = rnd.nextDouble() < p
private fun <T> pick(l: List<T>) = l[rnd.nextInt(l.size)]

private fun num(x: Float): Any = if (x.isFinite()) x.toDouble() else x.toString()
private fun num(x: Double): Any = if (x.isFinite()) x else x.toString()
private fun arr(a: FloatArray) = JSONArray().also { for (x in a) it.put(num(x)) }
private fun arr(a: DoubleArray) = JSONArray().also { for (x in a) it.put(num(x)) }
private fun floats(l: List<Float>) = arr(l.toFloatArray())
private fun <T> list(l: Iterable<T>, f: (T) -> Any?) = JSONArray().also { for (x in l) it.put(f(x) ?: JSONObject.NULL) }
private fun obj(vararg p: Pair<String, Any?>) = JSONObject().also { o ->
    for ((k, v) in p) o.put(k, when (v) { null -> JSONObject.NULL; is Float -> num(v); is Double -> num(v); else -> v })
}
private fun hash(s: String) = s.hashCode()

// ------------------------------------------------------------ random settings

private val catalog = EelCatalog.all.map { it.id }

private fun randomAutoEq(): AutoEqProfile = AutoEqProfile("Model ${i(1, 999)}", pick(listOf("oratory1990", "crinacle")), "results/x/y/z", f(-9f, 0f),
    List(i(1, 8)) { ParamFilter(pick(FilterType.entries.toList()), f(20f, 18000f), if (chance(.1)) 0f else f(-10f, 10f), f(.2f, 6f), chance(.9)) }, chance(.2))

private fun vdcText(sections: Int, rates: List<Int> = listOf(44100, 48000), feedback: Boolean = true): String =
    rates.joinToString("\n") { sr ->
        "SR_$sr:" + (0 until sections).flatMap {
            val k = Biquad.coeffs(FilterType.PK, f(40f, 12000f), f(-8f, 8f), f(.5f, 4f), sr.toDouble())
            val s = if (feedback) -1.0 else 1.0
            listOf(k[0], k[1], k[2], s * k[3], s * k[4])
        }.joinToString(",")
    }

private fun randomDdc(): DdcData = DdcParser.parse("ddc${i(1, 99)}", vdcText(i(1, 5), if (chance(.8)) listOf(44100, 48000) else listOf(48000)))!!

private fun randomHearing() = HearingResult(List(5) { f(0f, 8f) }, List(5) { if (chance(.3)) 0f else f(0f, 8f) }, "Phones")

private fun randomProfile(): Profile {
    val controls = ReverbControls(f(0f, 1f), f(0f, 1f), if (chance(.1)) 0f else f(0f, 1f), f(0f, 1f), f(0f, 1f), f(0f, 1f))
    val space = SpaceConfig(pick(RoomPreset.entries.toList()), controls, pick(VirtMode.entries.toList()), f(0f, 1f),
        if (chance(.1)) 0 else i(0, 100), if (chance(.3)) null else pick(SPACE_PRESETS).id)
    val tone = ToneConfig(pick(EqShape.entries.toList()), pick(EqShape.entries.toList()), i(0, 100),
        List(10) { if (chance(.2)) 0f else EqMath.clampGain(f(-12f, 12f)) },
        if (chance(.2)) 0 else i(0, 100), if (chance(.2)) 0 else i(0, 100), chance(.7), i(40, 250), pick(TargetCurve.entries.toList()),
        if (chance(.6)) 0f else f(-6f, 6f), if (chance(.6)) 0f else f(-6f, 6f), if (chance(.6)) 0 else i(-100, 100),
        if (chance(.15)) randomDdc() else null,
        if (chance(.6)) 0 else i(1, 100), if (chance(.6)) 0 else i(1, 100), if (chance(.6)) 0 else i(1, 100), chance(.2))
    fun on() = chance(.85)
    val sw = Switches(on(), on(), on(), on(), on(), on(), on(), on(), on(), on(), on(), on(), chance(.3), chance(.3), chance(.3))
    val capture = CaptureFx(i(0, 6), i(0, 100), if (chance(.4)) "" else pick(listOf("builtin:Church.flac", "user:room.wav")), f(-30f, 0f), chance(.4))
    var live = LiveProgConfig(chance(.3))
    repeat(i(0, 4)) { live = live.add(pick(catalog + "user:mine.eel")) }
    for (r in live.stack) if (chance(.3)) live = live.enable(r.id, false)
    live = live.copy(master = chance(.85), values = live.stack.filter { chance(.6) }.associate { r ->
        val text = scripts[r.id]
        r.id to (if (text == null) mapOf("gone" to 1f) else EelParser.parse(text).params.associate { it.key to f(it.min - 1f, it.max + 1f) })
    }.filterValues { it.isNotEmpty() })
    val fx = EffectsConfig(
        ParametricConfig(chance(.35), List(i(0, 6)) { PeqBand(pick(PeqType.entries.toList()), f(20f, 20000f), if (chance(.2)) 0f else f(-15f, 15f), f(.1f, 10f), pick(PeqChannel.entries.toList()), on()) }),
        CompanderConfig(chance(.3), f(.06f, .3f), i(0, 4), i(0, 3), CompanderConfig.DEFAULT_FREQS.map { it * f(.8f, 1.2f) }, List(7) { f(-1.2f, 1.2f) }),
        TubeConfig(chance(.3), f(-3f, 12f)), VirtualBassConfig(chance(.3), i(0, 100), i(60, 110)), DynLoudnessConfig(chance(.3), i(65, 90), i(0, 100)),
        HearingConfig(chance(.4), i(0, 100)), EarSafetyConfig(chance(.3), pick(SafetyMode.entries.toList()), chance(), i(65, 100), i(75, 130), chance()),
        live, ReverbEngineConfig(pick(ENGINE_REVERBS).first, chance(.3)), ConvolverOptions(pick(IrMode.entries.toList()), chance()))
    return Profile(space, tone, sw, if (chance(.7)) null else pick(EFFECT_STYLES).id, capture, fx)
}

/** Damages saved settings the way old versions and hand edits do. Nulls are only put where both JSON libraries agree. */
private fun damage(o: JSONObject) {
    val junk = listOf<Any>("abc", "12.7", "true", -1000, 1000, 2.5, true, JSONArray(), JSONObject())
    fun walk(x: JSONObject) {
        for (k in x.keySet().toList().sorted()) {
            val v = x.get(k)
            if (v is JSONObject && k != "values") walk(v)
            when {
                chance(.04) -> x.remove(k)
                chance(.04) && k !in listOf("values", "id", "convolverFile") -> x.put(k, pick(junk))
            }
        }
    }
    walk(o)
    if (chance(.15)) o.optJSONObject("fx")?.optJSONObject("liveprog")?.let { l ->
        // the 0.3.2 form with one slot
        l.remove("stack"); l.put("on", chance(.7)); l.put("script", pick(catalog)); if (chance()) l.put("picked", pick(catalog))
    }
    if (chance(.15)) o.optJSONObject("capture")?.remove("trimOn")
    if (chance(.1)) o.put("preset", JSONObject.NULL)
    if (chance(.1)) o.put("style", JSONObject.NULL)
}

// ------------------------------------------------------------ dumps

private fun dump(r: ReverbParams?) = r?.let {
    obj("v" to JSONArray(listOf(it.roomMb, it.roomHfMb, it.decayMs, it.decayHfRatio, it.reflectionsMb, it.reflectionsDelayMs, it.reverbMb, it.reverbDelayMs, it.diffusion, it.density)),
        "un" to JSONArray(it.unsupported.sorted()))
}
private fun dump(v: VirtParams?) = v?.let { obj("binaural" to it.binaural, "strength" to it.strength) }
private fun dump(m: MbcPlan) = obj("on" to m.on, "bands" to list(m.bands) { b ->
    JSONArray(listOf(b.enabled, num(b.cutoffHz), num(b.attackMs), num(b.releaseMs), num(b.ratio), num(b.thresholdDb), num(b.kneeDb), num(b.noiseGateDb), num(b.expanderRatio), num(b.preGainDb), num(b.postGainDb)))
})
private fun dump(l: LimiterCfg) = arr(floatArrayOf(l.attackMs, l.releaseMs, l.ratio, l.thresholdDb, l.postGainDb))
private fun dump(p: EffectPlan) = obj("reverb" to dump(p.reverb), "virt" to dump(p.virt), "eq" to arr(p.eqGains), "preamp" to p.preampDb,
    "limiter" to p.limiter, "loud" to p.loudnessMb, "dpOn" to p.dpOn, "eqOn" to p.eqStageOn, "post" to arr(p.postGains), "postOn" to p.postStageOn,
    "in" to arr(p.inputGainsDb), "mbc" to dump(p.mbc), "lim" to dump(p.limiterCfg),
    "layers" to p.breakdown?.let { b -> list(listOf(b.user, b.bass, b.autoEq, b.target, b.tilt, b.ddc, b.sum, b.parametric)) { arr(it) } })
private fun state(s: FxState?): Any? = when (s) { null -> null; FxState.Ok -> "ok"; is FxState.Unavailable -> "unavailable: ${s.why}"; is FxState.Failed -> "failed: ${s.error}" }
private fun dump(x: FxPlan) = obj("left" to list(x.left) { arr(it.toDoubleArray()) }, "right" to list(x.right) { arr(it.toDoubleArray()) },
    "ddc" to x.ddc?.let { hash(it) },
    "compander" to x.compander?.let { obj("tc" to it.timeConstant, "g" to it.granularity, "r" to it.resolution, "f" to floats(it.freqs), "gains" to floats(it.gains)) },
    "tube" to x.tube, "vbass" to x.virtualBass?.let { arr(floatArrayOf(it.strength, it.cutoffHz)) },
    "loud" to x.loudness?.let { arr(doubleArrayOf(it.referenceDb, it.strength)) }, "hearing" to x.hearing, "parametric" to x.parametric,
    "safety" to x.safety?.let { JSONArray(listOf(it.autoGuard, it.spikeGuard, it.maxSplDb, it.ceilingDba, it.paused)) },
    "scripts" to list(x.scripts.entries) { (slot, s) -> JSONArray(listOf(slot, s.id, s.text.length, hash(s.text))) },
    "scriptNotes" to JSONObject().also { o -> x.scriptNotes.forEach { (k, v) -> o.put(k, state(v)) } },
    "preset" to x.reverbPreset, "irMode" to x.irMode.name, "irNorm" to x.irNormalise,
    "notes" to JSONObject().also { o -> x.notes.forEach { (k, v) -> o.put(k.name, state(v)) } })
private fun dump(c: CapturePlan) = obj("graphicEq" to c.graphicEq, "l" to c.gainLeftDb, "r" to c.gainRightDb, "post" to c.postGainDb,
    "thr" to c.limiterThresholdDb, "rel" to c.limiterReleaseMs, "truePeak" to c.truePeak, "crossfeed" to c.crossfeedMode, "widen" to c.widen,
    "conv" to c.convolverFile, "session" to c.session?.let { dump(it) }, "fx" to dump(c.fx))

private val scripts = HashMap<String, String>()

private fun profiles(): JSONObject {
    val cases = JSONArray()
    var previous = Profile()
    repeat(240) { n ->
        val profile = randomProfile()
        val saved = ProfileJson.toJson(profile)
        if (n % 3 == 2) damage(saved)
        val p = ProfileJson.fromJson(saved)
        val cls = if (chance(.75)) DeviceClass.HEADPHONES else DeviceClass.SPEAKER
        val auto = if (chance(.35)) randomAutoEq() else null
        val ddc = if (chance(.1)) randomDdc() else null
        val hearing = if (chance(.6)) randomHearing() else null
        val have = p.fx.liveProg.slots().values.mapNotNull { id -> scripts[id]?.takeIf { chance(.95) }?.let { id to it } }.toMap()
        val speaker = cls == DeviceClass.SPEAKER
        val plan = EffectPlan.build(p, DeviceCaps.current(), cls, "r", auto, ddc)
        val capture = CapturePlan.build(p, plan, FxEnv(auto, ddc, hearing, have, speaker))
        val curve = CurveModel.build(plan)
        val o = obj("in" to saved, "cls" to cls.name, "autoEq" to auto?.let { ProfileJson.autoEq(it) }, "ddc" to ddc?.let { ddcJson(it) },
            "hearing" to hearing?.let { obj("l" to floats(it.left), "r" to floats(it.right)) }, "scripts" to JSONArray(have.keys.toList()),
            "saved" to ProfileJson.toJson(p), "plan" to dump(plan), "capture" to dump(capture),
            "curve" to obj("total" to arr(curve.total), "layers" to JSONArray(curve.layers.map { it.first }), "virt" to curve.virtLabel,
                "halo" to curve.reverb?.halo, "hf" to curve.reverb?.hfDamp, "range" to CurveModel.range(curve)),
            "pipeline" to list(listOf(false, true)) { captured ->
                list(PipelineStages.build(p, chance(.9).also { last = it }, captured, auto != null, ddc ?: p.tone.ddc, hearing != null, speaker)) { JSONArray(listOf(it.name, it.on)) }
                    .let { obj("on" to last, "stages" to it) }
            })
        if (n % 8 == 0) {
            o.put("mapped", DiagJson.mapped(p)); o.put("ui", DiagJson.ui(p).getJSONObject("sliderPercent"))
            o.put("diffFrom", ProfileJson.toJson(previous))
            o.put("diff", JSONArray(ChangeDiff.describe(previous, p, cls).sorted()))
        }
        previous = p
        cases.put(o)
    }
    return obj("cases" to cases)
}
private var last = false

private fun ddcJson(d: DdcData) = obj("name" to d.name, "sr" to d.sampleRate, "sections" to d.sections, "gains" to floats(d.gains), "text" to d.text)

// ------------------------------------------------------------ maths

private fun maths(): JSONObject {
    val o = JSONObject()
    val probe = floatArrayOf(20f, 55f, 200f, 997f, 3150f, 9000f, 16000f, 21000f)
    o.put("biquad", JSONArray().also { a ->
        repeat(300) { n ->
            val t = FilterType.entries[n % 3]
            val fc = if (n < 9) floatArrayOf(.1f, 30000f, 20f)[n / 3] else f(10f, 22000f)
            val g = f(-24f, 24f); val q = if (n % 17 == 0) 0f else f(.05f, 40f)
            val fs = pick(listOf(44100.0, 48000.0, 96000.0, 192000.0))
            val k = Biquad.coeffs(t, fc, g, q, fs)
            a.put(obj("t" to t.name, "fc" to fc, "g" to g, "q" to q, "fs" to fs, "k" to arr(k), "mag" to arr(FloatArray(probe.size) { Biquad.magDb(k, probe[it], fs) })))
        }
    })
    o.put("parametric", JSONArray().also { a ->
        repeat(60) {
            val bands = List(i(1, 8)) { PeqBand(pick(PeqType.entries.toList()), f(5f, 25000f), f(-20f, 20f), f(.01f, 20f), pick(PeqChannel.entries.toList()), chance(.9)) }
            val c = ParametricConfig(true, bands)
            val fs = pick(listOf(44100.0, 48000.0, 96000.0))
            a.put(obj("bands" to FxJsonBands(bands), "fs" to fs, "k" to list(bands) { arr(Parametric.coeffs(it, fs)) },
                "l" to arr(FloatArray(probe.size) { n -> Parametric.responseDb(c, probe[n], true, fs) }),
                "r" to arr(FloatArray(probe.size) { n -> Parametric.responseDb(c, probe[n], false, fs) }),
                "grid" to arr(Parametric.toGrid(c))))
        }
    })
    o.put("graphic", JSONArray().also { a ->
        repeat(20) {
            val g = List(10) { EqMath.clampGain(f(-12f, 12f)) }
            a.put(obj("gains" to floats(g), "bands" to floats(Parametric.fromGraphic(g).map { it.gainDb })))
        }
    })
    o.put("layers", JSONArray().also { a ->
        repeat(40) {
            val g = List(10) { f(-12f, 12f) }; val boost = f(0f, 10f); val corner = i(40, 250); val bt = f(-6f, 6f); val tt = f(-6f, 6f); val w = f(0f, 1f)
            a.put(obj("gains" to floats(g), "boost" to boost, "corner" to corner, "bt" to bt, "tt" to tt, "w" to w,
                "user" to arr(Layers.userCurve(g)), "bass" to arr(Layers.bassShelf(boost, corner)), "tilt" to arr(Layers.tilt(bt, tt)),
                "warmth" to arr(Biquad.toGrid(Layers.warmth(w)))))
        }
    })
    o.put("targets", list(TargetCurve.entries) { t -> obj("name" to t.name, "label" to t.label, "alone" to arr(Layers.target(t, false)), "autoEq" to arr(Layers.target(t, true))) })
    o.put("grid", obj("centers" to arr(Grid.CENTERS), "edges" to arr(Grid.EDGES), "labels" to JSONArray(List(Grid.N) { Grid.label(it) })))
    o.put("reverb", JSONArray().also { a ->
        repeat(200) {
            val c = ReverbControls(f(-.1f, 1.1f), f(-.1f, 1.1f), f(0f, 1f), f(-.1f, 1.1f), f(-.1f, 1.1f), f(-.1f, 1.1f))
            val amount = if (chance(.1)) 0f else f(0f, 1f)
            val p = ReverbMath.toParams(c, amount)
            a.put(obj("c" to ProfileJson.controls(c), "amount" to amount, "p" to dump(p), "decay" to ReverbMath.effectiveDecayMs(c), "base" to ReverbMath.decayBaseMs(c.decay),
                "size" to ReverbMath.sizeFactor(c.size), "wetDb" to ReverbMath.wetDb(c.wet), "label" to ReverbMath.sizeLabel(c.size),
                "virt" to VirtMode.entries.let { m -> list(m) { mode -> dump(VirtMath.toParams(mode, c.size, amount, cls = DeviceClass.SPEAKER)) } }))
        }
    })
    o.put("eqMath", JSONArray().also { a ->
        repeat(100) {
            val g = f(-20f, 20f); val y = f(-10f, 310f); val d = i(-10, 110)
            val gains = List(10) { f(-12f, 12f) }; val bass = f(0f, 10f); val lim = chance()
            val combined = EqMath.combined(gains, bass)
            val xs = FloatArray(i(2, 8)) { it * 10f + f(0f, 5f) }; val ys = FloatArray(xs.size) { f(0f, 200f) }
            a.put(obj("g" to g, "y" to y, "depth" to d, "clamp" to EqMath.clampGain(g), "toY" to EqMath.gainToY(g, 300f, 12f), "toGain" to EqMath.yToGain(y, 300f, 12f),
                "v" to floats(EqMath.shapeGains(EqShape.V, d)), "u" to floats(EqMath.shapeGains(EqShape.U, d)), "gains" to floats(gains), "bass" to bass, "lim" to lim,
                "combined" to arr(combined), "preamp" to EqMath.preampDb(combined, lim), "loudMb" to EqMath.loudnessMb(d),
                "xs" to arr(xs), "ys" to arr(ys), "spline" to list(EqMath.catmullRom(xs, ys)) { s -> arr(floatArrayOf(s.c1x, s.c1y, s.c2x, s.c2y, s.x, s.y)) }))
        }
    })
    o.put("dynamics", JSONArray().also { a ->
        repeat(120) {
            val dyn = if (chance()) 0f else f(0f, 12f); val comp = if (chance()) 0f else f(0f, 1.2f); val night = chance(.25); val w = if (chance()) 0f else f(0f, 1f)
            val bal = i(-120, 120); val x = f(-60f, 0f)
            a.put(obj("dyn" to dyn, "comp" to comp, "night" to night, "warm" to w, "plan" to dump(MbcMath.build(dyn, comp, night, w)), "balance" to bal,
                "balanceDb" to arr(Balance.gains(bal)), "static" to MbcMath.staticGainDb(x, dyn, -18f, 3f, comp), "x" to x))
        }
    })
    o.put("dose", JSONArray().also { a ->
        val log = DoseLog()
        var day = 20000L
        repeat(600) {
            if (chance(.03)) day += i(1, 4)
            val dt = if (chance(.05)) f(-1f, 20f).toDouble() else f(.5f, 9f).toDouble()
            val dba = if (chance(.02)) Float.NaN else f(20f, 110f)
            log.add(day, dt, dba)
            val s = log.snapshot(day, 70f, 1f)
            a.put(obj("day" to day, "dt" to dt, "dba" to dba, "today" to s.todayPercent, "week" to s.weekPercent, "min" to s.todayMinutes,
                "fraction" to DoseMath.fraction(dt, dba), "json" to if (it % 100 == 99) log.toJson() else null))
        }
    })
    o.put("volume", JSONArray().also { a ->
        repeat(120) {
            val max = i(0, 100); val index = i(-2, max + 2)
            val db = when (i(0, 4)) { 0 -> Float.NaN; 1 -> Float.NEGATIVE_INFINITY; 2 -> f(0f, 5f); else -> f(-120f, 0f) }
            val (l, s) = VolumeMath.attenuation(index, max, db)
            a.put(obj("index" to index, "max" to max, "db" to db, "l" to l, "s" to s))
        }
    })
    o.put("meters", JSONArray().also { a ->
        val m = MeterMath()
        var now = 1000L
        repeat(150) {
            now += i(10, 800)
            val input = FloatArray(2) { f(0f, 1.2f) }; val pre = FloatArray(2) { if (chance(.1)) 0f else f(0f, 1.5f) }; val out = FloatArray(2) { f(0f, 1f) }
            if (it == 80) m.reset()
            val s = m.update(now, input, pre, out, -1f, it)
            a.put(obj("now" to now, "i" to arr(input), "p" to arr(pre), "o" to arr(out), "reset" to (it == 80), "in" to floats(s.input), "pre" to floats(s.beforeLimiter),
                "out" to floats(s.output), "hold" to floats(s.hold), "clip" to JSONArray(s.clip), "excess" to s.excessDb,
                "lin" to BlockMath.linear(f(-40f, 10f).also { x -> lastDb = x }), "linOf" to lastDb, "ab" to BlockMath.compareGain(input[0] * input[0], input[1] * input[1], pre[0])))
        }
    })
    o.put("graph", JSONArray().also { a ->
        repeat(100) {
            val total = FloatArray(Grid.N) { f(-18f, 18f) * (if (it % 2 == 0) 1f else .5f) }
            val hz = f(10f, 24000f); val x = f(0f, 1f); val db = f(-20f, 20f)
            val xs = FloatArray(10) { f(0f, 300f) }; val ys = FloatArray(10) { f(0f, 200f) }; val tx = f(0f, 300f); val ty = f(0f, 200f)
            a.put(obj("total" to arr(total), "hz" to hz, "x" to x, "db" to db, "xf" to GraphMath.xFraction(hz), "fa" to GraphMath.freqAt(x), "yf" to GraphMath.yFraction(db, 15f),
                "dbAt" to GraphMath.dbAt(x, 24f), "range" to GraphMath.range(total), "resp" to GraphMath.responseAt(total, hz),
                "xs" to arr(xs), "ys" to arr(ys), "tx" to tx, "ty" to ty, "hit" to GraphMath.hit(xs, ys, tx, ty, 60f), "drag" to GraphMath.dragGain(db, x * 10f, hz / 1000f)))
        }
    })
    o.put("shapes", JSONArray().also { a ->
        repeat(200) {
            val s = it % 5; val q = f(0f, 6.29f); val t = f(0f, 100f); val e = f(0f, 1f)
            val x = f(-20f, 420f); val bar = i(0, 35); val amount = i(0, 100); val level = f(-.2f, 1.2f); val on = chance()
            a.put(obj("s" to s, "q" to q, "t" to t, "e" to e, "r" to HeroShapes.radius(s, q, t, e), "x" to x, "bar" to bar, "amount" to amount, "level" to level, "on" to on,
                "at" to VizMath.amountAt(x, 400f), "step" to VizMath.step(amount, bar - 17), "band" to VizMath.band(bar, 36, 56),
                "h" to VizMath.barHeight(level, on, 120f, 3f), "alpha" to VizMath.barAlpha(bar, 36, amount)))
        }
    })
    o.put("spectrum", JSONArray().also { a ->
        val smooth = SpectrumSmoother()
        listOf(64, 1024, 4096, 4096).forEach { size ->
            val tone = f(30f, 15000f); val amp = f(.01f, 1f)
            val x = FloatArray(size) { (amp * kotlin.math.sin(2 * Math.PI * tone * it / 48000).toFloat()) + f(-.05f, .05f) }
            val mags = SpectrumFft(size).analyze(x).copyOf()
            val bands = FloatArray(SpectrumBands.COUNT)
            SpectrumBands.map(mags, 48000f / size, bands)
            val dt = f(.005f, .05f); val speed = i(1, 10)
            val moving = smooth.step(bands, dt, speed)
            a.put(obj("x" to arr(x), "mags" to arr(mags), "bands" to arr(bands), "dt" to dt, "speed" to speed, "level" to arr(smooth.level), "peak" to arr(smooth.peak), "moving" to moving,
                "bandOf" to SpectrumBands.bandOf(tone), "tone" to tone))
        }
    })
    o.put("viz", JSONArray().also { a ->
        var cur = VizFrame()
        repeat(20) {
            val wave = ByteArray(256) { i(0, 255).toByte() }; val fft = ByteArray(256) { i(-128, 127).toByte() }
            val m = Viz.measure(wave, fft, 48000)
            cur = Viz.smooth(cur, m)
            fun d(v: VizFrame) = arr(floatArrayOf(v.rms, v.bass, v.mid, v.high, v.rmsDb, v.centroid))
            a.put(obj("wave" to JSONArray(wave.map { it.toInt() and 0xff }), "fft" to JSONArray(fft.map { it.toInt() }), "m" to d(m), "smooth" to d(cur)))
        }
    })
    val keys = listOf("A" to KeyEvent.KEYCODE_BUTTON_A, "B" to KeyEvent.KEYCODE_BUTTON_B, "X" to KeyEvent.KEYCODE_BUTTON_X, "Y" to KeyEvent.KEYCODE_BUTTON_Y,
        "L1" to KeyEvent.KEYCODE_BUTTON_L1, "R1" to KeyEvent.KEYCODE_BUTTON_R1, "L2" to KeyEvent.KEYCODE_BUTTON_L2, "R2" to KeyEvent.KEYCODE_BUTTON_R2,
        "DpadLeft" to KeyEvent.KEYCODE_DPAD_LEFT, "DpadRight" to KeyEvent.KEYCODE_DPAD_RIGHT, "DpadUp" to KeyEvent.KEYCODE_DPAD_UP, "DpadDown" to KeyEvent.KEYCODE_DPAD_DOWN,
        "DpadCenter" to KeyEvent.KEYCODE_DPAD_CENTER, "Enter" to KeyEvent.KEYCODE_ENTER, "NumpadEnter" to KeyEvent.KEYCODE_NUMPAD_ENTER, "Back" to KeyEvent.KEYCODE_BACK,
        "Escape" to KeyEvent.KEYCODE_ESCAPE, "Other" to 0)
    fun name(s: String?) = s?.replace("_", "")
    o.put("keys", list(keys) { (n, k) ->
        obj("key" to n, "action" to name(GamepadKeys.action(k)?.name), "graph" to list(listOf(false, true)) { e -> name(GamepadKeys.graph(e, k).name) },
            "parametric" to list(listOf(false, true)) { e -> name(GamepadKeys.parametric(e, k).name) })
    })
    o.put("tabs", JSONArray().also { a -> for (c in listOf(0, 1, 2, 7)) for (d in -4..4) a.put(obj("c" to c, "d" to d, "r" to GamepadKeys.tab(listOf(0, 1, 2), c, d))) })
    o.put("rules", JSONArray().also { a ->
        repeat(400) {
            val now = 100000L; fun t() = now - i(0, 60000) / (if (chance()) 1 else 20)
            val run = CaptureRules.Run(now, t(), t(), t(), t(), List(i(0, 2)) { t() }, if (chance()) t() else null)
            val closed = if (chance(.3)) null else t(); val seen = t()
            a.put(obj("now" to run.now, "started" to run.startedAt, "block" to run.lastBlockAt, "signal" to run.lastSignalAt, "seen" to run.seenAt,
                "active" to JSONArray(run.activeSince), "played" to run.lastPlayedAt, "verdict" to run.let { r -> CaptureRules.verdict(r).name },
                "closed" to closed, "seenAt" to seen, "still" to CaptureRules.stillPlaying(closed, seen)))
        }
    })
    o.put("ir", JSONArray().also { a ->
        repeat(6) {
            val ch = i(1, 4); val frames = if (it == 5) 3000 else i(1, 200)
            val ir = FloatArray(ch * frames) { if (chance(.7)) 0f else f(-2f, 2f) }
            val src = ir.copyOf()
            val gain = IrNorm.normalise(ir, ch, frames)
            a.put(obj("ch" to ch, "frames" to frames, "x" to arr(src), "gain" to gain, "y" to arr(ir)))
        }
    })
    return o
}
private var lastDb = 0f

private fun FxJsonBands(b: List<PeqBand>) = FxJson.toJson(EffectsConfig(parametric = ParametricConfig(true, b))).getJSONObject("peq").getJSONArray("bands")

// ------------------------------------------------------------ text and data

private fun text(assets: File): JSONObject {
    val o = JSONObject()
    val lines = listOf("Preamp: -6.2 dB", "preamp : 3 DB", "Preamp: . dB", "Filter 1: ON PK Fc 105 Hz Gain -2.5 dB Q 0.70", "Filter 2: OFF LSC Fc 105.0 Hz Gain 6 dB Q 0.7",
        "Filter: on hs Fc 10000 Hz Gain -3 dB", "Filter 3: ON PEAK Fc 1000 Hz", "Filter 4: ON LP Fc 100 Hz", "Filter 5: ON HSQ Fc 8000 Hz Gain 1.5 dB Q 1.41",
        "Filter 6: ON PK Fc abc Hz Gain 1 dB", "Filter 7: ON PK Fc 1.2.3 Hz", "# comment", "", "GraphicEQ: 20 -1.0; 25 2.0", "Filter 8: ON PEQ Fc -5 Hz Gain -1 dB Q -2")
    o.put("parametricText", JSONArray().also { a ->
        repeat(150) {
            val t = List(i(0, 8)) { pick(lines) }.joinToString(pick(listOf("\n", "\r\n", " ")))
            val r = AutoEqParser.parse(t)
            a.put(obj("text" to t, "preamp" to r?.first, "filters" to r?.let { p -> ProfileJson.autoEq(AutoEqProfile("", "", "", 0f, p.second)).getJSONArray("filters") }))
        }
    })
    val index = """
        # Index
        - [Sennheiser HD 600](./oratory1990/over-ear/Sennheiser%20HD%20600) by oratory1990
        - [Sony WF-1000XM5](./crinacle/711%20in-ear/Sony%20WF-1000XM5) by crinacle on 711
        - [Moondrop Aria (2021)](./Rtings/Bruel%20%26%20Kjaer%205128%20in-ear/Moondrop%20Aria%20(2021)) by Rtings on Bruel & Kjaer 5128
        - [Bad](./two/parts) by nobody
        - [Café 100% %zz](./a/b/Caf%C3%A9%20100%25) by x on y on z
        - [broken](not/relative/path) by y
        -[nospace](./a/b/c) by y
    """.trimIndent()
    val all = AutoEqParser.parseIndex(index)
    fun entry(e: AutoEqEntry) = JSONArray(listOf(e.name, e.rawPath, e.source, e.form, e.detail, e.path, e.sub, AutoEqParser.profileUrl(e)))
    o.put("index", obj("text" to index, "entries" to list(all, ::entry), "url" to AutoEqParser.INDEX_URL,
        "search" to list(listOf("", "sony", "HD 600", "oratory over-ear", "a", "zzz")) { q -> obj("q" to q, "names" to JSONArray(AutoEqParser.search(all, q).map { it.name })) }))
    o.put("pct", list(listOf("abc", "a b&c(1)~", "Café ü 100%", "%", "%2", "%zz", "%41%C3%A9", "😀 x/y")) { s -> JSONArray(listOf(s, Pct.encode(s), Pct.decode(s), Pct.decode(Pct.encode(s)))) })

    fun vdc(name: String, t: String) = obj("name" to name, "text" to t, "r" to DdcParser.parse(name, t)?.let { d -> ddcJson(d) })
    o.put("vdc", JSONArray().also { a ->
        for (file in File(assets, "DDC").listFiles()!!.sortedBy { it.name }) a.put(vdc(file.name, file.readText()))
        for (t in listOf("", "junk", "SR_48000:", "SR_48000:1,2,3", "SR_48000:1,0,0,3,3", "SR_48000:5000,0,0,0,0", "SR_48000:NaN,0,0,0,0", "sr_44100: 1 0 0 0 0",
            "SR_96000:1,0,0,0,0\nSR_22050:2,0,0,0,0", "SR_48000:1,0,0,2,-1", "SR_48000:1,0,0,0,0,7", "SR_48000:1e-4;0;0;0.5;-0.1\nSR_44100:1\t0\t0\t0\t0", "SR_48000:0,0,0,0,0"))
            a.put(vdc("broken", t))
        repeat(25) { a.put(vdc("random", vdcText(i(1, 8), pick(listOf(listOf(44100, 48000), listOf(48000), listOf(44100))), chance(.8)))) }
    })

    val ddcIndex = File(assets, "ddc_index.txt").readText()
    val ddc = DdcIndex.parse(ddcIndex)
    o.put("ddcIndex", obj("count" to ddc.size, "some" to list(ddc.filterIndexed { n, _ -> n % 37 == 0 }) { e -> JSONArray(listOf(e.name, e.repo, e.path, e.sub, DdcIndex.url(e))) },
        "search" to list(listOf("", "sony", "hd 6")) { q -> obj("q" to q, "names" to JSONArray(DdcIndex.search(ddc, q, 12).map { it.name })) },
        "tree" to JSONArray(DdcIndex.parseTree("""{"tree":[{"type":"blob","path":"a/b.VDC"},{"type":"tree","path":"c.vdc"},{"type":"blob","path":"d.txt"},{"type":"blob","path":"e.vdc"}]}""")),
        "broken" to JSONArray(DdcIndex.parseTree("nope"))))

    o.put("eel", JSONArray().also { a ->
        val extra = mapOf("extra" to "desc: Extra \n@init\nn = 2;\nm=0.5 ;\nx.y = 3;\nk = 7;\n@sample\n",
            "odd" to "desc:Odd\nmode:0<0,2,1{A, B ,C}>Mode\ngain:1<-3,3>Gain\nrev:<5,1,1>Bad\nabsent:0<0,1,1>No\nbad:0<1,2,1{a}>List\nstep:2<0,10,2.5>Step\ndup:1<0,1>One\ndup:1<0,9>Two\n@init\nmode = 1;\ngain=-9;\nrev=2;\nbad=1;\nstep = 4;\ndup=0.25;\n")
        for ((id, t) in scripts.toSortedMap() + extra) {
            val s = EelParser.parse(t)
            val values = s.params.associate { it.key to if (chance(.1)) Float.NaN else f(it.min - 2f, it.max + 2f) }
            val applied = EelParser.apply(t, values)
            a.put(obj("id" to id, "text" to if (id in scripts) null else t, "desc" to s.description,
                "params" to list(s.params) { p -> obj("key" to p.key, "label" to p.label, "def" to p.default, "value" to p.value, "min" to p.min, "max" to p.max, "step" to p.step,
                    "options" to JSONArray(p.options), "isInt" to p.isInt, "format" to p.format(p.value)) },
                "values" to JSONObject().also { v -> values.forEach { (k, x) -> v.put(k, num(x)) } }, "length" to applied.length, "hash" to hash(applied)))
        }
    })

    o.put("hearing", JSONArray().also { a ->
        repeat(40) {
            val r = randomHearing(); val s = if (it == 0) 0f else f(-.2f, 1.2f)
            val (l, rr) = Hearing.filters(r, s)
            a.put(obj("l" to floats(r.left), "r" to floats(r.right), "s" to s, "left" to list(l) { k -> arr(k) }, "right" to list(rr) { k -> arr(k) }))
        }
    })
    o.put("staircase", JSONArray().also { a ->
        repeat(12) { n ->
            val s = HearingStaircase()
            val steps = JSONArray()
            val limit = FloatArray(10) { f(-75f, -10f) }
            while (!s.done) {
                val act = if (chance(.02)) 2 else if (n % 2 == 0) { if (s.levelDb >= limit[s.index]) 1 else 0 } else i(0, 1)
                steps.put(JSONArray(listOf(act, num(s.levelDb), num(s.freq), s.rightEar)))
                if (act == 2) s.skip() else s.answer(act == 1)
            }
            a.put(obj("steps" to steps, "left" to floats(s.result().left), "right" to floats(s.result().right)))
        }
    })
    o.put("tone", JSONArray().also { a ->
        val t = HearingTone()
        listOf(Triple(1000f, -30f, false), Triple(250f, 0f, true), Triple(8000f, Float.NaN, false)).forEach { (hz, db, right) ->
            t.freq = hz; t.levelDb = db; t.rightEar = right
            val buf = FloatArray(2 * 12000)
            t.fill(buf, 12000)
            a.put(obj("freq" to hz, "db" to db, "right" to right, "samples" to arr(FloatArray(400) { buf[it * 60 + (if (right) 1 else 0)] })))
        }
    })
    val stored = mapOf("Bluetooth:AA" to randomHearing(), "Wired:x y" to randomHearing())
    o.put("hearingStore", obj("saved" to HearingStore.toJson(stored), "broken" to HearingStore.fromJson("{x").size,
        "short" to HearingStore.toJson(HearingStore.fromJson("""{"a":{"l":[1,99,-3],"r":["2"],"device":"d"}}"""))))
    val auto = mapOf("Bluetooth:AA" to AutoEqAssign("Bluetooth:AA", "Buds", randomAutoEq()), "Manual:hd" to AutoEqAssign("Manual:hd", "HD 600", randomAutoEq()))
    val dd = mapOf("Wired:w" to DdcAssign("Wired:w", "Cans", randomDdc()))
    fun route(cls: DeviceClass, kind: String, n: String, addr: String) = obj("cls" to cls.name, "kind" to kind, "name" to n, "address" to addr,
        "key" to RouteInfo(cls, kind, n, addr).key, "autoEq" to AutoEqStore.lookup(auto, RouteInfo(cls, kind, n, addr))?.key, "ddc" to DdcStore.lookup(dd, RouteInfo(cls, kind, n, addr))?.key)
    o.put("stores", obj("autoEq" to AutoEqStore.toJson(auto), "ddc" to DdcStore.toJson(dd), "routes" to JSONArray(listOf(
        route(DeviceClass.HEADPHONES, "Bluetooth", "Other", "AA"), route(DeviceClass.HEADPHONES, "Bluetooth", "hd 600", "BB"),
        route(DeviceClass.SPEAKER, "Bluetooth", "Buds", "AA"), route(DeviceClass.HEADPHONES, "Wired", "cans", ""), route(DeviceClass.HEADPHONES, "Wired", "w", "")))))

    o.put("catalog", obj("groups" to JSONArray(EelCatalog.GROUPS), "scripts" to list(EelCatalog.all) { s -> JSONArray(listOf(s.id, s.name, s.blurb, s.hidden, s.group)) }))
    o.put("rooms", list(RoomPreset.entries) { r -> obj("name" to r.name, "label" to r.label, "controls" to ProfileJson.controls(r.controls)) })
    o.put("spaces", list(SPACE_PRESETS) { s -> obj("saved" to ProfileJson.toJson(Profile(space = SpaceConfig().withPreset(s))), "id" to s.id, "label" to s.label) })
    o.put("styles", list(EFFECT_STYLES) { s -> obj("id" to s.id, "label" to s.label, "blurb" to s.blurb, "saved" to ProfileJson.toJson(s.apply(Profile()).copy(style = s.id))) })
    o.put("defaults", ProfileJson.toJson(Profile()))
    o.put("engineReverbs", list(ENGINE_REVERBS) { JSONArray(listOf(it.first, it.second)) })
    o.put("crossfeed", JSONArray(CROSSFEED_MODES))
    val labels = listOf(PeqType.entries.map { it.label }, PeqChannel.entries.map { it.label }, FilterType.entries.map { it.label }, SafetyMode.entries.map { it.label },
        IrMode.entries.map { it.label }, FxId.entries.map { it.label }, Toggle.entries.map { it.label }, DeviceClass.entries.map { it.label }, VirtMode.entries.map { it.label }, EqShape.entries.map { it.label })
    o.put("labels", list(labels) { JSONArray(it) })
    o.put("format", JSONArray().also { a ->
        val values = listOf(0f, -0f, 1.005f, 2.675f, -0.004f, 0.125f, 31.5f, 1e-7f, 123456.79f, -12.345f) + List(100) { f(-30f, 30f) } + List(40) { i(-3000, 3000) / 200f }
        for (v in values) a.put(obj("v" to v, "one" to "%.1f".format(v), "two" to "%.2f".format(v), "str" to v.toString(), "dstr" to v.toDouble().toString()))
    })
    return o
}

fun main(args: Array<String>) {
    // Windows has no probing: every range is the documented one, as in DeviceCaps.Full
    DeviceCaps.active = DeviceCaps("builtin", false, emptyMap(), 0, 1000, -3000, 3000, -60f, 30f)
    val out = File(args[0]); val assets = File(args[1])
    for (file in File(assets, "Liveprog").listFiles()!!.sortedBy { it.name }) scripts["builtin:${file.name}"] = file.readText()
    fun write(name: String, o: JSONObject) = File(out, "$name.json.gz").outputStream().use { s -> GZIPOutputStream(s).use { it.write(o.toString().toByteArray()) } }
    write("text", text(assets))
    write("maths", maths())
    write("profiles", profiles())
}
