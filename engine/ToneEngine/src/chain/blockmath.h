// Allocation-free helpers for interleaved stereo float blocks (BlockMath.kt).
#pragma once

#include <algorithm>
#include <cmath>

namespace tone::blockmath {

inline float Linear(float db) { return std::pow(10.0f, db / 20.0f); }

// Largest absolute sample per channel: out[0] left, out[1] right.
inline void Peaks(const float* buf, int frames, float* out)
{
    float l = 0, r = 0;
    for (int f = 0; f < frames; f++) {
        const float a = std::fabs(buf[2 * f]), b = std::fabs(buf[2 * f + 1]);
        if (a > l) l = a;
        if (b > r) r = b;
    }
    out[0] = l;
    out[1] = r;
}

inline float MeanSquare(const float* buf, int frames)
{
    float sum = 0;
    for (int i = 0; i < frames * 2; i++) sum += buf[i] * buf[i];
    return sum / (frames * 2);
}

// Copies src into dst with per-channel gain ramped from the old value to the new one, so changes do not click.
inline void Gain(const float* src, float* dst, int frames, float from_l, float from_r, float to_l, float to_r)
{
    for (int f = 0; f < frames; f++) {
        const float t = (f + 1.0f) / frames;
        dst[2 * f] = src[2 * f] * (from_l + (to_l - from_l) * t);
        dst[2 * f + 1] = src[2 * f + 1] * (from_r + (to_r - from_r) * t);
    }
}

// Moves buf towards other: the share of other starts at mix, moves to target by 1/fade_frames per frame and
// the value it reaches is returned.
inline float Crossfade(float* buf, const float* other, int frames, float mix, float target, int fade_frames)
{
    float m = mix;
    const float step = 1.0f / fade_frames;
    for (int f = 0; f < frames; f++) {
        m = m < target ? std::min(target, m + step) : std::max(target, m - step);
        buf[2 * f] += (other[2 * f] - buf[2 * f]) * m;
        buf[2 * f + 1] += (other[2 * f + 1] - buf[2 * f + 1]) * m;
    }
    return m;
}

// Gain for the original in an A/B comparison: matches its short-term RMS to the processed signal, but never
// lifts its peak above full scale.
inline float CompareGain(float processed_ms, float original_ms, float original_peak)
{
    const float match = original_ms > 1e-10f && processed_ms > 1e-10f ? std::sqrt(processed_ms / original_ms) : 1.0f;
    return original_peak > 0 ? std::min(match, 1.0f / original_peak) : match;
}

}  // namespace tone::blockmath
