// Tone post-processing: runs on the audio thread after DfxDsp (via DfxDsp::setPostProcess).
// Chain: compressor -> crossfeed -> spatial -> reverb -> limiter -> meters.
// Real-time rules: no locks, no allocation, no system calls. Parameters arrive through atomics;
// all state lives in fixed-size static buffers sized for 192 kHz.

#include "tone.h"
#include "engine.h"
#include "DfxDsp.h"

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstring>

namespace {

constexpr float kPi = 3.14159265358979f;

struct Params {
    std::atomic<int> enabled[TONE_POST_COUNT] = {};
    std::atomic<float> p[TONE_POST_COUNT][TONE_POST_MAX_PARAMS] = {};
    std::atomic<bool> power{true};
    std::atomic<unsigned> version{0};
};
Params g_params;

struct Meters {
    std::atomic<float> peak_l{0}, peak_r{0}, true_peak{0};
    std::atomic<float> lufs_m{-70}, lufs_s{-70};
    std::atomic<int> clipped{0};
    std::atomic<float> gain_reduction{0};
};
Meters g_meters;

inline float DbToGain(float db) { return std::pow(10.0f, db / 20.0f); }
inline float GainToDb(float g) { return g <= 1e-9f ? -180.0f : 20.0f * std::log10(g); }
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

// Freeverb-style reverb: 4 combs and 2 allpasses per channel.
constexpr int kCombMax = 6200;
constexpr int kAllpassMax = 2600;
struct Comb {
    float buf[kCombMax] = {};
    int len = 1, pos = 0;
    float store = 0;
    float Run(float x, float feedback, float damp)
    {
        float y = buf[pos];
        store = y * (1 - damp) + store * damp;
        buf[pos] = x + store * feedback;
        if (++pos >= len) pos = 0;
        return y;
    }
};
struct Allpass {
    float buf[kAllpassMax] = {};
    int len = 1, pos = 0;
    float Run(float x)
    {
        float b = buf[pos];
        float y = -x + b;
        buf[pos] = x + b * 0.5f;
        if (++pos >= len) pos = 0;
        return y;
    }
};

constexpr int kDelayMax = 256;
struct Delay {
    float buf[kDelayMax] = {};
    int pos = 0;
    float Run(float x, int d)
    {
        buf[pos] = x;
        int r = pos - d;
        if (r < 0) r += kDelayMax;
        float y = buf[r];
        if (++pos >= kDelayMax) pos = 0;
        return y;
    }
};

struct State {
    int rate = 0;
    // Reverb
    Comb comb[2][4];
    Allpass ap[2][2];
    // Crossfeed / spatial
    float xf_lp[2] = {};
    float xf_a = 0;
    Delay xf_delay[2];
    int xf_d = 0;
    float sp_lp[2] = {};
    float sp_a = 0;
    Delay sp_delay[2];
    int sp_d = 0;
    // Compressor / limiter envelopes
    float comp_env = 0;
    float lim_gain = 1;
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
    const float scale = rate / 44100.0f;
    const int combs[4] = {1116, 1188, 1277, 1356};
    const int aps[2] = {556, 441};
    for (int c = 0; c < 2; c++) {
        for (int i = 0; i < 4; i++) {
            s.comb[c][i].len = std::clamp(int((combs[i] + c * 23) * scale), 1, kCombMax);
            s.comb[c][i].pos = 0;
        }
        for (int i = 0; i < 2; i++) {
            s.ap[c][i].len = std::clamp(int((aps[i] + c * 23) * scale), 1, kAllpassMax);
            s.ap[c][i].pos = 0;
        }
    }
    s.xf_a = std::exp(-2.0f * kPi * 700.0f / rate);
    s.xf_d = std::clamp(int(0.0003f * rate), 1, kDelayMax - 1);
    s.sp_a = std::exp(-2.0f * kPi * 2500.0f / rate);
    s.sp_d = std::clamp(int(0.0006f * rate), 1, kDelayMax - 1);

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

float P(int fx, int i) { return g_params.p[fx][i].load(std::memory_order_relaxed); }
bool On(int fx) { return g_params.enabled[fx].load(std::memory_order_relaxed) != 0; }

void PostProcess(float* samples, int frames, int channels, int rate, void*)
{
    if (samples == nullptr || frames <= 0 || channels <= 0 || rate < 8000 || rate > 192000) {
        return;
    }
    State& s = g_state;
    if (s.rate != rate) {
        Setup(rate);
    }
    const bool power = g_params.power.load(std::memory_order_relaxed);
    const bool comp = power && On(TONE_POST_COMPRESSOR);
    const bool xfeed = power && On(TONE_POST_CROSSFEED) && channels >= 2;
    const bool spatial = power && On(TONE_POST_SPATIAL) && channels >= 2;
    const bool reverb = power && On(TONE_POST_REVERB);
    const bool limit = power && On(TONE_POST_LIMITER);

    // Compressor parameters.
    const float c_thr = P(TONE_POST_COMPRESSOR, 0);
    const float c_ratio = std::max(1.0f, P(TONE_POST_COMPRESSOR, 1));
    const float c_att = std::exp(-1.0f / (std::max(0.1f, P(TONE_POST_COMPRESSOR, 2)) * 0.001f * rate));
    const float c_rel = std::exp(-1.0f / (std::max(1.0f, P(TONE_POST_COMPRESSOR, 3)) * 0.001f * rate));
    const float c_makeup = DbToGain(P(TONE_POST_COMPRESSOR, 4));
    // Crossfeed, spatial, reverb.
    const float xf_amt = std::clamp(P(TONE_POST_CROSSFEED, 0), 0.0f, 1.0f) * 0.45f;
    const float width = std::clamp(P(TONE_POST_SPATIAL, 0), 0.0f, 1.0f);
    const float r_mix = std::clamp(P(TONE_POST_REVERB, 0), 0.0f, 1.0f) * 0.5f;
    const float r_fb = 0.7f + std::clamp(P(TONE_POST_REVERB, 1), 0.0f, 1.0f) * 0.28f;
    const float r_damp = std::clamp(P(TONE_POST_REVERB, 2), 0.0f, 1.0f) * 0.4f;
    // Limiter.
    const float l_ceiling = DbToGain(std::min(0.0f, P(TONE_POST_LIMITER, 0)));
    const float l_rel = std::exp(-1.0f / (std::max(5.0f, P(TONE_POST_LIMITER, 1)) * 0.001f * rate));

    float peak[2] = {0, 0};
    float tpeak = 0;
    float max_gr = 0;
    int clipped = 0;

    for (int f = 0; f < frames; f++) {
        float* x = samples + size_t(f) * channels;
        float l = x[0];
        float r = channels >= 2 ? x[1] : x[0];

        if (comp) {
            float level = std::max(std::fabs(l), std::fabs(r));
            float coef = level > s.comp_env ? c_att : c_rel;
            s.comp_env = level + coef * (s.comp_env - level);
            float over = GainToDb(s.comp_env) - c_thr;
            float g = c_makeup;
            if (over > 0) {
                float gr = over - over / c_ratio;
                g *= DbToGain(-gr);
                max_gr = std::max(max_gr, gr);
            }
            l *= g;
            r *= g;
        }
        if (xfeed) {
            float dl = s.xf_delay[0].Run(l, s.xf_d);
            float dr = s.xf_delay[1].Run(r, s.xf_d);
            s.xf_lp[0] = dl + s.xf_a * (s.xf_lp[0] - dl);
            s.xf_lp[1] = dr + s.xf_a * (s.xf_lp[1] - dr);
            float nl = l + xf_amt * s.xf_lp[1];
            float nr = r + xf_amt * s.xf_lp[0];
            float norm = 1.0f / (1.0f + xf_amt * 0.5f);
            l = nl * norm;
            r = nr * norm;
        }
        if (spatial) {
            // Widen the side signal, then add a delayed, head-shadowed copy of each side to the other.
            float mid = 0.5f * (l + r);
            float side = 0.5f * (l - r) * (1.0f + width * 1.2f);
            l = mid + side;
            r = mid - side;
            float dl = s.sp_delay[0].Run(l, s.sp_d);
            float dr = s.sp_delay[1].Run(r, s.sp_d);
            s.sp_lp[0] = dl + s.sp_a * (s.sp_lp[0] - dl);
            s.sp_lp[1] = dr + s.sp_a * (s.sp_lp[1] - dr);
            float amt = 0.25f * width;
            float nl = l - amt * s.sp_lp[1];
            float nr = r - amt * s.sp_lp[0];
            l = nl;
            r = nr;
        }
        if (reverb) {
            float in = (l + r) * 0.015f;
            float out[2];
            for (int c = 0; c < 2; c++) {
                float acc = 0;
                for (int i = 0; i < 4; i++) {
                    acc += s.comb[c][i].Run(in, r_fb, r_damp);
                }
                for (int i = 0; i < 2; i++) {
                    acc = s.ap[c][i].Run(acc);
                }
                out[c] = acc;
            }
            l = l * (1.0f - r_mix * 0.5f) + out[0] * r_mix * 3.0f;
            r = r * (1.0f - r_mix * 0.5f) + out[1] * r_mix * 3.0f;
        }
        if (limit) {
            float level = std::max(std::fabs(l), std::fabs(r));
            float target = level > l_ceiling ? l_ceiling / level : 1.0f;
            s.lim_gain = target < s.lim_gain ? target : target + l_rel * (s.lim_gain - target);
            l *= s.lim_gain;
            r *= s.lim_gain;
            l = std::clamp(l, -l_ceiling, l_ceiling);
            r = std::clamp(r, -l_ceiling, l_ceiling);
            max_gr = std::max(max_gr, -GainToDb(s.lim_gain));
        }

        x[0] = l;
        if (channels >= 2) {
            x[1] = r;
        }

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
    AtomicMax(g_meters.gain_reduction, max_gr);
    if (clipped) {
        g_meters.clipped.fetch_add(clipped, std::memory_order_relaxed);
    }
}

}  // namespace

namespace tone {

DfxDspPostProcessFn PostProcessFn() { return &PostProcess; }

void SetPostPower(bool on) { g_params.power.store(on); }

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
        g_params.p[effect][i].store(params[i], std::memory_order_relaxed);
    }
    g_params.enabled[effect].store(enabled != 0 ? 1 : 0, std::memory_order_relaxed);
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
