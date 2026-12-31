/*
 * The chain: environmental reverb, loudness enhancer, virtualizer, dynamics processing. This is the
 * order Android gives Tone's four effects on a session. Tone creates them as dynamics, reverb,
 * virtualizer, loudness, and AudioFlinger (EffectChain::getInsertIndex_l) places them by their
 * descriptor flags: reverb and loudness ask to be first, virtualizer and dynamics to be last.
 */

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstring>
#include <mutex>
#include <new>

#if defined(_M_X64) || defined(__SSE__)
#include <xmmintrin.h>
#define TONE_AFX_SSE 1
#endif

#include "stages.h"

namespace toneafx {
namespace {

constexpr float kFadeSeconds = 0.012f;

struct Settings {
    tone_reverb reverb{};
    tone_dynamics dynamics{};
    int reverbOn = 0, loudnessOn = 0, virtualizerOn = 0, dynamicsOn = 0;
    int loudnessMb = 0, strength = 0;
    unsigned reverbSerial = 0, dynamicsSerial = 0;
};

/* Latest value from one writer to one reader without waiting on either side. */
class Mailbox {
public:
    void publish(const Settings& s) {
        slots_[back_] = s;
        back_ = middle_.exchange(back_ | kNew, std::memory_order_acq_rel) & ~kNew;
    }
    const Settings* take() {
        if (!(middle_.load(std::memory_order_relaxed) & kNew)) return nullptr;
        front_ = middle_.exchange(front_, std::memory_order_acq_rel) & ~kNew;
        return &slots_[front_];
    }

private:
    static constexpr int kNew = 4;
    Settings slots_[3];
    int front_ = 0, back_ = 1;
    std::atomic<int> middle_{2};
};

/* How much of a stage is in the signal, moving 0..1 over 12 ms. */
struct Fade {
    float value = 0, step = 0;
    int warm = 0; /* frames still to run unheard */
    bool on = false;

    bool active() const { return on || value > 0; }
    /* true when the stage starts from rest and needs clearing */
    bool set(bool wanted, int warmFrames) {
        const bool starting = wanted && !active();
        on = wanted;
        if (starting) warm = warmFrames;
        return starting;
    }
    float next() {
        if (warm > 0) {
            --warm;
            return value;
        }
        value = on ? std::min(1.0f, value + step) : std::max(0.0f, value - step);
        return value;
    }
};

}  // namespace
}  // namespace toneafx

using namespace toneafx;

struct tone_afx {
    std::unique_ptr<Reverb> reverb;
    std::unique_ptr<Loudness> loudness;
    std::unique_ptr<Virtualizer> virtualizer;
    std::unique_ptr<Dynamics> dynamics;

    std::mutex control; /* between setters only */
    Settings shadow;
    Mailbox mailbox;
    std::atomic<bool> resetWanted{false};

    Fade reverbFade, loudnessFade, virtualizerFade, dynamicsFade;
    unsigned reverbSeen = 0, dynamicsSeen = 0;
    int warmReverb = 0, warmVirtualizer = 0;
    float scratch[2 * kFrames];
};

namespace {

void apply(tone_afx& fx, const Settings& s) {
    if (s.reverbSerial != fx.reverbSeen) {
        fx.reverbSeen = s.reverbSerial;
        fx.reverb->set(s.reverb);
    }
    /* run unheard until the delay lines are full, so that no echo starts abruptly */
    if (fx.reverbFade.set(s.reverbOn != 0, fx.warmReverb)) fx.reverb->clear();
    fx.loudness->set(s.loudnessMb);
    if (fx.loudnessFade.set(s.loudnessOn != 0, 0)) fx.loudness->clear();
    fx.virtualizer->set(s.strength);
    /* the library ramps its own mixers for some 100 ms after clearing */
    if (fx.virtualizerFade.set(s.virtualizerOn != 0, fx.warmVirtualizer)) fx.virtualizer->clear();
    if (s.dynamicsSerial != fx.dynamicsSeen) {
        fx.dynamicsSeen = s.dynamicsSerial;
        fx.dynamics->set(s.dynamics);
    }
    if (fx.dynamicsFade.set(s.dynamicsOn != 0, fx.dynamics->warmUp())) fx.dynamics->clear();
}

/* out = io + fade * (wet - io), or io + fade * wet for a stage that only adds */
void mix(Fade& f, float* io, const float* wet, bool adds) {
    for (int i = 0; i < kFrames; ++i) {
        const float g = f.next();
        for (int c = 0; c < 2; ++c) {
            float& x = io[2 * i + c];
            x += g * (adds ? wet[2 * i + c] : wet[2 * i + c] - x);
        }
    }
}

template <typename F>
void publish(tone_afx* fx, F change) {
    if (!fx) return;
    std::lock_guard<std::mutex> lock(fx->control);
    change(fx->shadow);
    fx->mailbox.publish(fx->shadow);
}

}  // namespace

extern "C" {

void tone_afx_dynamics_neutral(tone_dynamics* p, const float* eq_cutoffs_hz) {
    static const float grid[TONE_AFX_EQ_BANDS] = {20,   25,   31.5f, 40,   50,   63,   80,    100,
                                                  125,  160,  200,   250,  315,  400,  500,   630,
                                                  800,  1000, 1250,  1600, 2000, 2500, 3150,  4000,
                                                  5000, 6300, 8000,  10000, 12500, 16000};
    static const float mbc[TONE_AFX_MBC_BANDS] = {140, 1000, 5000, 20000};
    *p = tone_dynamics{};
    for (int i = 0; i < TONE_AFX_EQ_BANDS; ++i) {
        const float edge = eq_cutoffs_hz              ? eq_cutoffs_hz[i]
                           : i == TONE_AFX_EQ_BANDS - 1 ? 20000.0f
                                                        : std::sqrt(grid[i] * grid[i + 1]);
        p->pre_cutoff_hz[i] = p->post_cutoff_hz[i] = edge;
    }
    for (int b = 0; b < TONE_AFX_MBC_BANDS; ++b) p->mbc[b] = {0, mbc[b], 20, 200, 1, 0, 0, -90, 1, 0, 0};
    p->limiter_attack_ms = 3;
    p->limiter_release_ms = 80;
    p->limiter_ratio = 12;
    p->limiter_threshold_db = -2;
}

tone_afx* tone_afx_create(int sample_rate) {
    if (sample_rate < 8000 || sample_rate > 192000) return nullptr;
    try {
        std::unique_ptr<tone_afx> fx(new tone_afx());
        fx->reverb = Reverb::create(sample_rate);
        fx->virtualizer = Virtualizer::create(sample_rate);
        if (!fx->reverb || !fx->virtualizer) return nullptr;
        fx->loudness.reset(new Loudness(sample_rate));
        fx->dynamics.reset(new Dynamics(sample_rate));
        tone_afx_dynamics_neutral(&fx->shadow.dynamics, nullptr);
        fx->shadow.reverb = {-400, -1000, 1490, 830, -2600, 7, -1000, 11, 1000, 1000};
        fx->shadow.reverbSerial = fx->shadow.dynamicsSerial = 1;
        fx->reverbSeen = fx->dynamicsSeen = 1;
        fx->reverb->set(fx->shadow.reverb);
        fx->dynamics->set(fx->shadow.dynamics);
        fx->warmReverb = sample_rate / 5;
        fx->warmVirtualizer = sample_rate / 10;
        const float step = 1.0f / (kFadeSeconds * sample_rate);
        fx->reverbFade.step = fx->loudnessFade.step = step;
        fx->virtualizerFade.step = fx->dynamicsFade.step = step;
        return fx.release();
    } catch (const std::bad_alloc&) {
        return nullptr;
    }
}

void tone_afx_destroy(tone_afx* fx) { delete fx; }

void tone_afx_process(tone_afx* fx, float* io, int frames) {
    if (!fx || !io || frames != kFrames) return;
#ifdef TONE_AFX_SSE
    /* decaying tails must not run into denormals */
    const unsigned csr = _mm_getcsr();
    _mm_setcsr(csr | 0x8040);
#endif
    /* a value that is not a number would stay in the filters for good */
    for (int i = 0; i < 2 * kFrames; ++i)
        if (!std::isfinite(io[i])) io[i] = 0;

    if (const Settings* s = fx->mailbox.take()) apply(*fx, *s);
    if (fx->resetWanted.exchange(false)) {
        fx->reverb->clear();
        fx->loudness->clear();
        fx->virtualizer->clear();
        fx->dynamics->clear();
    }

    float* wet = fx->scratch;
    if (fx->reverbFade.active()) {
        fx->reverb->process(io, wet);
        mix(fx->reverbFade, io, wet, true);
    }
    if (fx->loudnessFade.active()) {
        fx->loudness->process(io, wet);
        mix(fx->loudnessFade, io, wet, false);
    }
    if (fx->virtualizerFade.active()) {
        fx->virtualizer->process(io, wet);
        mix(fx->virtualizerFade, io, wet, false);
    }
    if (fx->dynamicsFade.active()) {
        fx->dynamics->process(io, wet);
        mix(fx->dynamicsFade, io, wet, false);
    }
#ifdef TONE_AFX_SSE
    _mm_setcsr(csr);
#endif
}

void tone_afx_set_reverb(tone_afx* fx, const tone_reverb* params, int on) {
    publish(fx, [&](Settings& s) {
        if (params) {
            s.reverb = *params;
            ++s.reverbSerial;
        }
        s.reverbOn = on;
    });
}

void tone_afx_set_loudness(tone_afx* fx, int on, int gain_mb) {
    publish(fx, [&](Settings& s) {
        s.loudnessOn = on;
        s.loudnessMb = gain_mb;
    });
}

void tone_afx_set_virtualizer(tone_afx* fx, int on, int strength) {
    publish(fx, [&](Settings& s) {
        s.virtualizerOn = on;
        s.strength = strength;
    });
}

void tone_afx_set_dynamics(tone_afx* fx, const tone_dynamics* params, int on) {
    publish(fx, [&](Settings& s) {
        if (params) {
            s.dynamics = *params;
            ++s.dynamicsSerial;
        }
        s.dynamicsOn = on;
    });
}

void tone_afx_reset(tone_afx* fx) {
    if (fx) fx->resetWanted.store(true);
}

int tone_afx_latency_frames(const tone_afx* fx) { return fx ? fx->dynamics->latency() : 0; }

}  // extern "C"
