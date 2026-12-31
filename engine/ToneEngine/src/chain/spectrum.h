// Ten octave band levels of a stretch of interleaved stereo, for the visualiser.
#pragma once

#include <algorithm>
#include <cmath>
#include <complex>
#include <utility>
#include <vector>

namespace tone {

constexpr int kSpectrumFrames = 4096;
constexpr int kSpectrumBandCount = 10;

// Band i is the octave around 31.25 * 2^i Hz. Each value is 0.01 to 1, covering -60 to 0 dBFS.
inline void SpectrumBands(const float* stereo, int frames, int rate, float* out)
{
    for (int b = 0; b < kSpectrumBandCount; b++) out[b] = 0.01f;
    if (frames < kSpectrumFrames || rate <= 0) return;
    constexpr int n = kSpectrumFrames;
    constexpr float pi = 3.14159265358979f;
    std::vector<std::complex<float>> x(n);
    for (int i = 0; i < n; i++) {
        const float window = 0.5f - 0.5f * std::cos(2 * pi * i / n);
        x[i] = window * 0.5f * (stereo[2 * i] + stereo[2 * i + 1]);
    }
    // radix-2 FFT
    for (int i = 1, j = 0; i < n; i++) {
        int bit = n >> 1;
        for (; j & bit; bit >>= 1) j ^= bit;
        j ^= bit;
        if (i < j) std::swap(x[i], x[j]);
    }
    for (int length = 2; length <= n; length <<= 1) {
        const std::complex<float> step = std::polar(1.0f, -2 * pi / length);
        for (int at = 0; at < n; at += length) {
            std::complex<float> w(1, 0);
            for (int k = 0; k < length / 2; k++, w *= step) {
                const std::complex<float> a = x[at + k], b = x[at + k + length / 2] * w;
                x[at + k] = a + b;
                x[at + k + length / 2] = a - b;
            }
        }
    }
    for (int b = 0; b < kSpectrumBandCount; b++) {
        const float centre = 31.25f * float(1 << b);
        const int from = std::max(1, int(centre / std::sqrt(2.0f) * n / rate));
        const int to = std::min(n / 2, std::max(from + 1, int(centre * std::sqrt(2.0f) * n / rate)));
        float power = 0;
        for (int k = from; k < to; k++) power += std::norm(x[k]);
        // a full-scale sine reads 0 dB (Hann window: coherent gain 1/2, noise bandwidth 1.5 bins)
        const float amplitude = std::sqrt(power / 1.5f) * 4 / n;
        const float db = amplitude > 1e-6f ? 20 * std::log10(amplitude) : -120.0f;
        out[b] = std::clamp((db + 60) / 60, 0.01f, 1.0f);
    }
}

}  // namespace tone
