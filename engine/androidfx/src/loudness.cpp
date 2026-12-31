/*
 * Android's LoudnessEnhancer, for stereo. Taken from frameworks/av media/libeffects/loudness
 * (EffectLoudnessEnhancer.cpp, dsp/core/dynamic_range_compression*):
 *
 * Copyright (C) 2013 The Android Open Source Project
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
 * Changes: one plain stereo loop without Android's vector types; standard logf instead of the
 * approximation; a new gain is approached over some milliseconds.
 */

#include <algorithm>
#include <cmath>

#include "stages.h"

namespace toneafx {
namespace {

constexpr float kFullScale = 32768.0f;
constexpr float kLimit = 32767.0f;
constexpr float kMinLog = 0.032767f;
constexpr float kSlope = 1.0f / 7.0f - 1.0f;
constexpr float kTauAttack = 0.001f;
constexpr float kTauRelease = 0.015f;
constexpr float kTauGain = 0.01f; /* how fast a new target gain is taken */

/* linear gain to knee threshold in dB, as measured by the authors at gains 1..5 */
float kneeDb(float gain) {
    static const float y[5] = {-8.0f, -8.0f, -8.5f, -9.0f, -10.0f};
    const float x = std::clamp(gain, 1.0f, 5.0f) - 1.0f;
    const int i = std::min(static_cast<int>(x), 3);
    return y[i] + (x - i) * (y[i + 1] - y[i]);
}

}  // namespace

Loudness::Loudness(int rate)
    : alphaAttack_(std::exp(-1.0f / (kTauAttack * rate))),
      alphaRelease_(std::exp(-1.0f / (kTauRelease * rate))),
      alphaGain_(std::exp(-1.0f / (kTauGain * rate))) {
    set(0);
    amp_ = targetAmp_;
}

void Loudness::set(int gain_mb) {
    targetAmp_ = std::pow(10.0f, std::clamp(gain_mb, -3000, 3000) / 2000.0f);
    /* knee in the natural log domain of 16 bit sample values */
    kneeThreshold_ = 0.11512925f * kneeDb(targetAmp_) + 10.397177f;
}

void Loudness::clear() {
    state_ = 0.0f;
    gain_ = 1.0f;
    amp_ = targetAmp_;
}

void Loudness::process(const float* in, float* out) {
    float amp = amp_;
    for (int i = 0; i < kFrames; ++i) {
        amp = targetAmp_ + alphaGain_ * (amp - targetAmp_);
        const float l = in[2 * i] * amp * kFullScale;
        const float r = in[2 * i + 1] * amp * kFullScale;
        const float peak = std::max(std::fabs(l), std::fabs(r));
        const float over = std::log(std::max(peak, kMinLog)) - kneeThreshold_;
        const float cv = std::max(over, 0.0f) * kSlope;
        const float prev = state_;
        const float alpha = (cv <= state_) ? alphaAttack_ : alphaRelease_;
        state_ = alpha * state_ + (1.0f - alpha) * cv;
        gain_ *= std::exp(state_ - prev);
        out[2 * i] = std::clamp(l * gain_, -kLimit, kLimit) / kFullScale;
        out[2 * i + 1] = std::clamp(r * gain_, -kLimit, kLimit) / kFullScale;
    }
    amp_ = amp;
}

}  // namespace toneafx
