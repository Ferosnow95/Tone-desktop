// Tone post-processing: runs on the audio thread after DfxDsp (via DfxDsp::setPostProcess).
// The chain (chain/chain.h) does the processing; this file meters its output and keeps the current app's
// post effects working on top of it.
// Real-time rules on the audio thread: no locks, no allocation, no waiting.

#include "tone.h"
#include "engine.h"
#include "jdsp_loader.h"
#include "DfxDsp.h"

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstring>
#include <iterator>
#include <mutex>
#include <string>

namespace {

constexpr float kPi = 3.14159265358979f;

// What the current app asks of tone_set_post_effect, kept so that a new engine gets it too.
struct Post {
    bool enabled[TONE_POST_COUNT] = {};
    bool limiter_set = false;  // the app has said whether it wants the limiter
    float p[TONE_POST_COUNT][TONE_POST_MAX_PARAMS] = {};
};
std::mutex g_post_mutex;
Post g_post;
std::string g_eq;  // graphic EQ text, empty for flat
float g_gain_l = 0, g_gain_r = 0;
std::atomic<tone::Chain*> g_chain{nullptr};
std::atomic<bool> g_power{true};

// The reverb card's choices, in the order of Tone for Android's list.
constexpr int kReverbs[] = {20, 19, 0, 1, 2, 4, 5, 7, 8, 9, 11};

struct Meters {
    std::atomic<float> peak_l{0}, peak_r{0}, true_peak{0};
    std::atomic<float> lufs_m{-70}, lufs_s{-70};
    std::atomic<int> clipped{0};
    std::atomic<float> gain_reduction{0};
};
Meters g_meters;

inline void AtomicMax(std::atomic<float>& a, float v)
{
    float cur = a.load(std::memory_order_relaxed);
    while (v > cur && !a.compare_exchange_weak(cur, v, std::memory_order_relaxed)) {
    }
}

struct Biquad {
    float b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0, z1 = 0, z2 = 0;
    float Run(float x)
    {
        float y = b0 * x + z1;
        z1 = b1 * x - a1 * y + z2;
        z2 = b2 * x - a2 * y;
        return y;
    }
};

struct State {
    int rate = 0;
    // K-weighting and loudness windows (in blocks of 100 ms)
    Biquad kw[2][2];
    double block_sum = 0;
    int block_n = 0, block_len = 4800;
    double blocks[30] = {};
    int block_i = 0, block_count = 0;
    // True-peak: simple 4x linear-phase estimate using previous sample
    float prev[2] = {};
};
State g_state;

void Setup(int rate)
{
    State& s = g_state;
    s.rate = rate;
    // ITU-R BS.1770 K-weighting: high shelf then RLB high-pass, bilinear design for any rate.
    for (int c = 0; c < 2; c++) {
        double f0 = 1681.974450955533, G = 3.999843853973347, Q = 0.7071752369554196;
        double K = std::tan(kPi * f0 / rate);
        double Vh = std::pow(10.0, G / 20.0), Vb = std::pow(Vh, 0.4996667741545416);
        double a0 = 1.0 + K / Q + K * K;
        Biquad& sh = s.kw[c][0];
        sh = Biquad{};
        sh.b0 = float((Vh + Vb * K / Q + K * K) / a0);
        sh.b1 = float(2.0 * (K * K - Vh) / a0);
        sh.b2 = float((Vh - Vb * K / Q + K * K) / a0);
        sh.a1 = float(2.0 * (K * K - 1.0) / a0);
        sh.a2 = float((1.0 - K / Q + K * K) / a0);
        f0 = 38.13547087602444;
        Q = 0.5003270373238773;
        K = std::tan(kPi * f0 / rate);
        a0 = 1.0 + K / Q + K * K;
        Biquad& hp = s.kw[c][1];
        hp = Biquad{};
        hp.b0 = 1.0f;
        hp.b1 = -2.0f;
        hp.b2 = 1.0f;
        hp.a1 = float(2.0 * (K * K - 1.0) / a0);
        hp.a2 = float((1.0 - K / Q + K * K) / a0);
    }
    s.block_len = std::max(1, rate / 10);
    s.block_sum = 0;
    s.block_n = 0;
    s.block_i = 0;
    s.block_count = 0;
}

void PostProcess(float* samples, int frames, int channels, int rate, void*)
{
    if (samples == nullptr || frames <= 0 || channels <= 0 || rate < 8000 || rate > 384000) {
        return;
    }
    tone::Chain* chain = g_chain.load(std::memory_order_acquire);
    if (chain != nullptr) {
        chain->Process(samples, frames, channels, rate);
        AtomicMax(g_meters.gain_reduction, -chain->LimiterReductionDb());
    }
    State& s = g_state;
    if (s.rate != rate) {
        Setup(rate);
    }

    float peak[2] = {0, 0};
    float tpeak = 0;
    int clipped = 0;

    for (int f = 0; f < frames; f++) {
        float* x = samples + size_t(f) * channels;
        float l = x[0];
        float r = channels >= 2 ? x[1] : x[0];

        // Meters (first two channels).
        peak[0] = std::max(peak[0], std::fabs(l));
        peak[1] = std::max(peak[1], std::fabs(r));
        float mid_l = 0.5f * (l + s.prev[0]);
        float mid_r = 0.5f * (r + s.prev[1]);
        tpeak = std::max(tpeak, std::max(std::max(std::fabs(l), std::fabs(r)), std::max(std::fabs(mid_l), std::fabs(mid_r))));
        s.prev[0] = l;
        s.prev[1] = r;
        if (std::fabs(l) >= 1.0f || std::fabs(r) >= 1.0f) {
            clipped++;
        }
        float kl = s.kw[0][1].Run(s.kw[0][0].Run(l));
        float kr = s.kw[1][1].Run(s.kw[1][0].Run(r));
        s.block_sum += double(kl) * kl + double(kr) * kr;
        if (++s.block_n >= s.block_len) {
            s.blocks[s.block_i] = s.block_sum / s.block_n;
            s.block_i = (s.block_i + 1) % 30;
            s.block_count = std::min(s.block_count + 1, 30);
            s.block_sum = 0;
            s.block_n = 0;
            auto lufs = [&](int n) {
                n = std::min(n, s.block_count);
                if (n == 0) return -70.0f;
                double sum = 0;
                for (int i = 0; i < n; i++) {
                    sum += s.blocks[(s.block_i - 1 - i + 30) % 30];
                }
                double ms = sum / n;
                return ms <= 1e-10 ? -70.0f : float(-0.691 + 10.0 * std::log10(ms));
            };
            g_meters.lufs_m.store(lufs(4), std::memory_order_relaxed);
            g_meters.lufs_s.store(lufs(30), std::memory_order_relaxed);
        }
    }
    AtomicMax(g_meters.peak_l, peak[0]);
    AtomicMax(g_meters.peak_r, peak[1]);
    AtomicMax(g_meters.true_peak, tpeak);
    if (clipped) {
        g_meters.clipped.fetch_add(clipped, std::memory_order_relaxed);
    }
}

// Applies one of the current app's effects to the engine. Caller holds g_post_mutex.
void Apply(const tone::JdspApi& api, ToneJdsp* engine, int effect)
{
    const bool on = g_post.enabled[effect];
    const float* p = g_post.p[effect];
    switch (effect) {
    case TONE_POST_REVERB: {
        const int count = static_cast<int>(std::size(kReverbs));
        api.set_reverb(engine, on, kReverbs[std::clamp(static_cast<int>(std::lround(p[0])), 0, count - 1)]);
        break;
    }
    case TONE_POST_CROSSFEED: {
        // custom BS2B: 700 Hz cut, feed from 1 to 9.5 dB (in tenths)
        const int feed = 10 + static_cast<int>(std::lround(std::clamp(p[0], 0.0f, 1.0f) * 85.0f));
        api.set_crossfeed(engine, on, 99, 700, feed);
        break;
    }
    case TONE_POST_SPATIAL:
        api.set_stereo_enhancement(engine, on, std::clamp(p[0], 0.0f, 1.0f) * 100.0f);
        break;
    case TONE_POST_LIMITER:
        // the engine's limiter is always there: off means its own defaults
        api.set_limiter(engine, on ? std::min(-0.1f, p[0]) : -0.1f, on ? std::max(5.0f, p[1]) : 60.0f);
        break;
    default:
        break;  // the compressor is not carried over
    }
}

void ApplyAll(const tone::JdspApi& api, ToneJdsp* engine, void*)
{
    std::lock_guard<std::mutex> guard(g_post_mutex);
    for (int effect = 0; effect < TONE_POST_COUNT; effect++) {
        if (g_post.enabled[effect]) Apply(api, engine, effect);
    }
    if (!g_eq.empty()) api.set_graphic_eq(engine, 1, g_eq.c_str());
}

}  // namespace

namespace tone {

DfxDspPostProcessFn PostProcessFn() { return &PostProcess; }

void CreateChain()
{
    if (g_chain.load() != nullptr) return;
    Chain* chain = new Chain(LoadJdsp(), &ApplyAll);
    chain->SetPower(g_power.load());
    bool limiter_set = false, limiter_on = false;
    float left = 0, right = 0;
    {
        // not held while calling the chain, which takes its own lock first
        std::lock_guard<std::mutex> guard(g_post_mutex);
        limiter_set = g_post.limiter_set;
        limiter_on = g_post.enabled[TONE_POST_LIMITER];
        left = g_gain_l;
        right = g_gain_r;
    }
    chain->SetGain(left, right);
    if (limiter_set) chain->SetTruePeak(limiter_on);
    g_chain.store(chain, std::memory_order_release);
}

Chain* EngineChain() { return g_chain.load(std::memory_order_acquire); }

void SetEngineEq(const std::string& graphic_eq)
{
    {
        std::lock_guard<std::mutex> guard(g_post_mutex);
        if (g_eq == graphic_eq) return;
        g_eq = graphic_eq;
    }
    if (Chain* chain = EngineChain()) {
        chain->WithEngine(0, [&](const JdspApi& api, ToneJdsp* engine) {
            std::lock_guard<std::mutex> guard(g_post_mutex);
            api.set_graphic_eq(engine, !g_eq.empty(), g_eq.c_str());
            return 0;
        });
    }
}

void SetEngineGain(float left_db, float right_db)
{
    {
        std::lock_guard<std::mutex> guard(g_post_mutex);
        g_gain_l = left_db;
        g_gain_r = right_db;
    }
    if (Chain* chain = EngineChain()) chain->SetGain(left_db, right_db);
}

void SetPostPower(bool on)
{
    g_power.store(on);
    if (Chain* chain = EngineChain()) chain->SetPower(on);
}

}  // namespace tone

extern "C" {

int32_t tone_set_post_effect(int32_t effect, int32_t enabled, const float* params, int32_t count)
{
    if (effect < 0 || effect >= TONE_POST_COUNT || count < 0 || count > TONE_POST_MAX_PARAMS || (count > 0 && params == nullptr)) {
        return TONE_ERR_INVALID_ARG;
    }
    for (int32_t i = 0; i < count; i++) {
        if (!std::isfinite(params[i])) {
            return TONE_ERR_INVALID_ARG;
        }
    }
    bool changed = false;
    {
        std::lock_guard<std::mutex> guard(g_post_mutex);
        const bool on = enabled != 0;
        changed = g_post.enabled[effect] != on || !std::equal(params, params + count, g_post.p[effect]);
        g_post.enabled[effect] = on;
        if (effect == TONE_POST_LIMITER) g_post.limiter_set = true;
        std::copy(params, params + count, g_post.p[effect]);
    }
    tone::Chain* chain = tone::EngineChain();
    if (chain == nullptr || !changed || effect == TONE_POST_COMPRESSOR) {
        return TONE_OK;
    }
    // switching or reloading an effect is faded around; the limiter's settings are taken over directly
    const bool fade = effect != TONE_POST_LIMITER;
    if (fade) chain->Gate(true, 300);
    chain->WithEngine(0, [&](const tone::JdspApi& api, ToneJdsp* engine) {
        std::lock_guard<std::mutex> guard(g_post_mutex);
        Apply(api, engine, effect);
        return 0;
    });
    if (fade) chain->Gate(false, 0);
    // as on Android, the look-ahead (true peak) limiter is used only while the limiter is switched on
    if (effect == TONE_POST_LIMITER) chain->SetTruePeak(enabled != 0);
    return TONE_OK;
}

int32_t tone_get_meters(ToneMeters* meters)
{
    if (meters == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    // Peaks are "since the last read".
    meters->peak_l = g_meters.peak_l.exchange(0);
    meters->peak_r = g_meters.peak_r.exchange(0);
    float tp = g_meters.true_peak.exchange(0);
    meters->true_peak_db = tp <= 1e-9f ? -180.0f : 20.0f * std::log10(tp);
    meters->lufs_momentary = g_meters.lufs_m.load();
    meters->lufs_short = g_meters.lufs_s.load();
    meters->clipped_samples = g_meters.clipped.exchange(0);
    meters->gain_reduction_db = g_meters.gain_reduction.exchange(0);
    return TONE_OK;
}

}
