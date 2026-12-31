/* The stages behind tone_afx.h. All processing takes TONE_AFX_FRAMES stereo frames and, after
 * construction, allocates nothing. */
#pragma once

#include <memory>

#include "tone_afx.h"

namespace toneafx {

constexpr int kFrames = TONE_AFX_FRAMES;

class Reverb {
public:
    static std::unique_ptr<Reverb> create(int rate);
    ~Reverb();
    void set(const tone_reverb& p);
    void clear();
    /* Writes the reverb alone (no dry signal) to wet. */
    void process(const float* in, float* wet);

private:
    Reverb() = default;
    struct Impl;
    std::unique_ptr<Impl> d;
};

class Virtualizer {
public:
    static std::unique_ptr<Virtualizer> create(int rate);
    ~Virtualizer();
    void set(int strength);
    void clear();
    void process(const float* in, float* out);

private:
    Virtualizer() = default;
    struct Impl;
    std::unique_ptr<Impl> d;
};

class Loudness {
public:
    explicit Loudness(int rate);
    void set(int gain_mb);
    void clear();
    void process(const float* in, float* out);

private:
    float kneeThreshold_ = 0, state_ = 0, gain_ = 1;
    float alphaAttack_, alphaRelease_, alphaGain_;
    float amp_ = 1, targetAmp_ = 1;
};

class Dynamics {
public:
    explicit Dynamics(int rate);
    ~Dynamics();
    void set(const tone_dynamics& p);
    void clear();
    void process(const float* in, float* out);
    int latency() const;
    int warmUp() const; /* frames to run before the output is the signal again */

private:
    struct Impl;
    std::unique_ptr<Impl> d;
};

}  // namespace toneafx
