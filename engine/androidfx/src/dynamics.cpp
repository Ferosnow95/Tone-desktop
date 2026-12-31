/*
 * Android's DynamicsProcessing engine (the frequency resolution variant), for stereo. Ported from
 * frameworks/av media/libeffects/dynamicsproc (dsp/DPFrequency.cpp, dsp/RDsp.h,
 * EffectDynamicsProcessing.cpp):
 *
 * Copyright (C) 2018 The Android Open Source Project
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *      http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
 * Changes: fixed stereo and band counts; an own radix-2 FFT instead of Eigen; no allocation while
 * processing; both channels share one limiter link group (Android's default); bins above the last
 * EQ band take the input gain instead of whatever they held before.
 */

#include <algorithm>
#include <cmath>
#include <complex>
#include <cstring>
#include <vector>

#include "stages.h"

namespace toneafx {
namespace {

using Cpx = std::complex<float>;

constexpr float kMinEnvelope = 1e-6f;
constexpr double kPi = 3.14159265358979323846;
/* what DynamicsProcessing.Config asks for when the app does not say, as Tone does not */
constexpr float kFrameMs = 10.0f;

float dbToLinear(float db) { return std::pow(10.0f, db / 20.0f); }

class Fft {
public:
    explicit Fft(int n) : n_(n), twiddle_(n / 2), reverse_(n) {
        for (int i = 0; i < n / 2; ++i) {
            const double a = -2.0 * kPi * i / n;
            twiddle_[i] = Cpx(static_cast<float>(std::cos(a)), static_cast<float>(std::sin(a)));
        }
        for (int i = 0, j = 0; i < n; ++i) {
            reverse_[i] = j;
            int bit = n >> 1;
            for (; j & bit; bit >>= 1) j ^= bit;
            j |= bit;
        }
    }

    void forward(Cpx* x) const { run(x, false); }
    /* without the 1/n */
    void inverse(Cpx* x) const { run(x, true); }

private:
    void run(Cpx* x, bool inv) const {
        for (int i = 0; i < n_; ++i)
            if (i < reverse_[i]) std::swap(x[i], x[reverse_[i]]);
        for (int len = 2; len <= n_; len <<= 1) {
            const int half = len / 2, stride = n_ / len;
            for (int i = 0; i < n_; i += len) {
                for (int k = 0; k < half; ++k) {
                    const Cpx w = twiddle_[k * stride];
                    const float wr = w.real(), wi = inv ? -w.imag() : w.imag();
                    const Cpx b = x[i + k + half];
                    const Cpx t(b.real() * wr - b.imag() * wi, b.real() * wi + b.imag() * wr);
                    x[i + k + half] = x[i + k] - t;
                    x[i + k] += t;
                }
            }
        }
    }

    int n_;
    std::vector<Cpx> twiddle_;
    std::vector<int> reverse_;
};

struct Range {
    size_t start = 0, stop = 0;
};

struct Fifo {
    std::vector<float> data;
    size_t read = 0, write = 0, count = 0;
    void resize(size_t n) {
        data.assign(n, 0.0f);
        clear();
    }
    void clear() { read = write = count = 0; }
    void push(float v) {
        if (count == data.size()) return;
        data[write] = v;
        write = (write + 1) % data.size();
        ++count;
    }
    float pop() {
        if (!count) return 0.0f;
        const float v = data[read];
        read = (read + 1) % data.size();
        --count;
        return v;
    }
};

struct Channel {
    Fifo in, out;
    std::vector<float> input, output, tail, preFactor, postFactor;
    std::vector<Cpx> spectrum;
    Range mbc[TONE_AFX_MBC_BANDS];
    float mbcEnvelope[TONE_AFX_MBC_BANDS] = {};
    float limiterEnvelope = 0;
    float limiterFactor = 1;
};

}  // namespace

struct Dynamics::Impl {
    int rate, block, hop, bins;
    float blocksPerSecond, windowRms;
    std::vector<float> window;
    Fft fft;
    tone_dynamics p{};
    Channel ch[2];

    static int blockFor(int rate) {
        const int desired = static_cast<int>(kFrameMs * rate / 1000.0f);
        int n = 8;
        while (n < desired && n < 16384) n <<= 1;
        return n;
    }

    explicit Impl(int r)
        : rate(r), block(blockFor(r)), hop(block / 2), bins(1 + block / 2), window(block), fft(block) {
        blocksPerSecond = static_cast<float>(rate) / hop;
        /* a Hann window over the whole block, split into analysis and synthesis halves */
        float sum = 0;
        for (int i = 0; i < block; ++i) {
            const float w = static_cast<float>(0.5 * (1.0 - std::cos(2.0 * kPi * i / (block - 1))));
            window[i] = std::sqrt(w);
            sum += window[i] * window[i];
        }
        windowRms = std::max(std::sqrt(sum / block), kMinEnvelope);
        for (Channel& c : ch) {
            c.in.resize(4 * static_cast<size_t>(block));
            c.out.resize(4 * static_cast<size_t>(block));
            c.input.assign(block, 0);
            c.output.assign(block, 0);
            c.tail.assign(block - hop, 0);
            c.preFactor.assign(bins, 1);
            c.postFactor.assign(bins, 1);
            c.spectrum.assign(block, Cpx());
        }
    }

    Range range(float cutoff, size_t binStart) const {
        const size_t maxBin = block / 2;
        const float raw = 0.5f + cutoff * static_cast<float>(block) / static_cast<float>(rate);
        const size_t stop = (!std::isfinite(raw) || raw < 0.0f) ? 0
                            : (raw > static_cast<float>(maxBin)) ? maxBin
                                                                  : static_cast<size_t>(raw);
        return {binStart, stop};
    }

    void eqFactors(std::vector<float>& factor, const float* cutoff, const float* gain, float base) const {
        std::fill(factor.begin(), factor.end(), base);
        size_t next = 0;
        for (int b = 0; b < TONE_AFX_EQ_BANDS; ++b) {
            const Range r = range(cutoff[b], next);
            next = r.stop + 1;
            const float f = dbToLinear(gain[b]) * base;
            for (size_t k = r.start; k <= r.stop && k < static_cast<size_t>(bins); ++k) factor[k] = f;
        }
    }

    void set(const tone_dynamics& n) {
        bool cutoffs = false;
        for (int b = 0; b < TONE_AFX_MBC_BANDS; ++b) cutoffs |= n.mbc[b].cutoff_hz != p.mbc[b].cutoff_hz;
        p = n;
        for (int i = 0; i < 2; ++i) {
            Channel& c = ch[i];
            const float inGain = dbToLinear(p.input_gain_db[i]);
            if (p.pre_eq_on)
                eqFactors(c.preFactor, p.pre_cutoff_hz, p.pre_gain_db, inGain);
            else
                std::fill(c.preFactor.begin(), c.preFactor.end(), inGain);
            eqFactors(c.postFactor, p.post_cutoff_hz, p.post_gain_db, 1.0f);
            if (cutoffs) {
                size_t next = 0;
                for (int b = 0; b < TONE_AFX_MBC_BANDS; ++b) {
                    c.mbc[b] = range(p.mbc[b].cutoff_hz, next);
                    next = c.mbc[b].stop + 1;
                    c.mbcEnvelope[b] = 0;
                }
            }
        }
    }

    float follow(float level, float previous, float attackMs, float releaseMs) const {
        const float tau = (level > previous ? attackMs : releaseMs) / 1000.0f;
        const float theta = std::exp(-1.0f / (tau * blocksPerSecond));
        return (1.0f - theta) * level + theta * previous;
    }

    float rms(float energy) const { return std::sqrt(energy * 2) / (block * windowRms); }

    void firstStages(Channel& c) {
        for (int i = 0; i < block; ++i) c.spectrum[i] = Cpx(c.input[i] * window[i], 0.0f);
        fft.forward(c.spectrum.data());
        const size_t maxBin = block / 2;

        for (size_t k = 0; k < maxBin; ++k) c.spectrum[k] *= c.preFactor[k];

        if (p.mbc_on) {
            for (int b = 0; b < TONE_AFX_MBC_BANDS; ++b) {
                const tone_mbc_band& band = p.mbc[b];
                const Range r = c.mbc[b];
                const float preGain = dbToLinear(band.pre_gain_db);
                float energy = 0;
                for (size_t k = r.start; k <= r.stop && k < maxBin; ++k)
                    energy += std::norm(c.spectrum[k]) * preGain * preGain;
                float env = follow(rms(energy), c.mbcEnvelope[b], band.attack_ms, band.release_ms);
                c.mbcEnvelope[b] = env;
                env = std::max(env, kMinEnvelope);
                const float envDb = 20 * std::log10(env);
                const float slope = 1.0f / band.ratio - 1.0f;
                const float halfKnee = band.knee_db / 2;
                float level = envDb;
                if (envDb > band.threshold_db + halfKnee) {
                    level = envDb + slope * (envDb - band.threshold_db);
                } else if (envDb > band.threshold_db - halfKnee) {
                    const float t = envDb - band.threshold_db + halfKnee;
                    level = envDb + slope * t * t / (halfKnee * 4);
                } else if (envDb < band.noise_gate_db) {
                    level = band.noise_gate_db - band.expander_ratio * (band.noise_gate_db - envDb);
                }
                const float factor = dbToLinear(level - envDb) * dbToLinear(band.post_gain_db);
                for (size_t k = r.start; k <= r.stop && k < maxBin; ++k) c.spectrum[k] *= factor;
            }
        }

        if (p.post_eq_on)
            for (size_t k = 0; k < maxBin; ++k) c.spectrum[k] *= c.postFactor[k];

        c.limiterFactor = 1;
        if (p.limiter_on) {
            float energy = 0;
            for (size_t k = 0; k < maxBin; ++k) energy += std::norm(c.spectrum[k]);
            const float env = follow(rms(energy), c.limiterEnvelope, p.limiter_attack_ms, p.limiter_release_ms);
            c.limiterEnvelope = env;
            const float envDb = 20 * std::log10(env);
            if (envDb > p.limiter_threshold_db)
                c.limiterFactor = dbToLinear((1.0f / p.limiter_ratio - 1.0f) * (envDb - p.limiter_threshold_db));
        }
    }

    void lastStages(Channel& c, float linked) {
        const size_t maxBin = block / 2;
        if (p.limiter_on) {
            const float f = linked * dbToLinear(p.limiter_post_gain_db);
            for (size_t k = 0; k < maxBin; ++k) c.spectrum[k] *= f;
        }
        /* a real signal: the upper half mirrors the lower */
        for (size_t k = 1; k < maxBin; ++k) c.spectrum[block - k] = std::conj(c.spectrum[k]);
        c.spectrum[0] = Cpx(c.spectrum[0].real(), 0);
        c.spectrum[maxBin] = Cpx(c.spectrum[maxBin].real(), 0);
        fft.inverse(c.spectrum.data());
        const float scale = 1.0f / block;
        for (int i = 0; i < block; ++i) c.output[i] = c.spectrum[i].real() * scale * window[i];
    }

    void process(const float* in, float* out) {
        for (int i = 0; i < kFrames; ++i) {
            ch[0].in.push(in[2 * i]);
            ch[1].in.push(in[2 * i + 1]);
        }
        const int overlap = block - hop;
        while (ch[0].in.count >= static_cast<size_t>(hop)) {
            for (Channel& c : ch) {
                std::copy(c.input.begin() + hop, c.input.end(), c.input.begin());
                for (int k = 0; k < hop; ++k) c.input[overlap + k] = c.in.pop();
                firstStages(c);
            }
            const float linked = std::min(ch[0].limiterFactor, ch[1].limiterFactor);
            for (Channel& c : ch) {
                lastStages(c, linked);
                for (int k = 0; k < overlap; ++k) {
                    c.output[k] += c.tail[k];
                    c.tail[k] = c.output[hop + k];
                }
                for (int k = 0; k < hop; ++k) c.out.push(c.output[k]);
            }
        }
        const int available = static_cast<int>(std::min<size_t>(ch[0].out.count, kFrames));
        const int fill = kFrames - available;
        std::memset(out, 0, sizeof(float) * 2 * fill);
        for (int i = fill; i < kFrames; ++i) {
            out[2 * i] = ch[0].out.pop();
            out[2 * i + 1] = ch[1].out.pop();
        }
    }

    void clear() {
        for (Channel& c : ch) {
            c.in.clear();
            c.out.clear();
            std::fill(c.input.begin(), c.input.end(), 0.0f);
            std::fill(c.tail.begin(), c.tail.end(), 0.0f);
            std::fill(std::begin(c.mbcEnvelope), std::end(c.mbcEnvelope), 0.0f);
            c.limiterEnvelope = 0;
        }
    }
};

Dynamics::Dynamics(int rate) : d(new Impl(rate)) {}
Dynamics::~Dynamics() = default;
void Dynamics::set(const tone_dynamics& p) { d->set(p); }
void Dynamics::clear() { d->clear(); }
void Dynamics::process(const float* in, float* out) { d->process(in, out); }
/* one hop of overlap, plus the wait for a whole hop when it is longer than the caller's block */
int Dynamics::latency() const { return d->hop + std::max(0, d->hop - kFrames); }
int Dynamics::warmUp() const { return latency() + d->block; }

}  // namespace toneafx
