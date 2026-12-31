/* The part of Android's audio_utils BiquadFilter that the LVM library uses.
 * Transposed direct form II, coefficients { b0, b1, b2, a1, a2 }, interleaved channels. */
#pragma once

/* the library relies on the real header for these */
#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <map>
#include <vector>
#include <cstddef>
#include <memory>

namespace android::audio_utils {

constexpr size_t kBiquadNumCoefs = 5;

template <typename T>
class BiquadFilter {
public:
    static constexpr size_t kMaxChannels = 8;

    explicit BiquadFilter(size_t channels = 1) { setChannels(channels); }

    template <typename C>
    BiquadFilter(size_t channels, const C& coefs) {
        setChannels(channels);
        setCoefficients(coefs);
    }

    void setChannels(size_t channels) {
        const size_t n = channels < kMaxChannels ? channels : kMaxChannels;
        if (n != mChannels) {
            mChannels = n;
            clear();
        }
    }

    template <typename C>
    bool setCoefficients(const C& coefs) {
        for (size_t i = 0; i < kBiquadNumCoefs; ++i) mCoefs[i] = coefs[i];
        return true;
    }

    void clear() {
        for (size_t c = 0; c < kMaxChannels; ++c) mS1[c] = mS2[c] = T(0);
    }

    void process(T* out, const T* in, size_t frames) {
        const T b0 = mCoefs[0], b1 = mCoefs[1], b2 = mCoefs[2], a1 = mCoefs[3], a2 = mCoefs[4];
        for (size_t c = 0; c < mChannels; ++c) {
            T s1 = mS1[c], s2 = mS2[c];
            for (size_t i = c, end = frames * mChannels; i < end; i += mChannels) {
                const T x = in[i];
                const T y = b0 * x + s1;
                s1 = b1 * x - a1 * y + s2;
                s2 = b2 * x - a2 * y;
                out[i] = y;
            }
            mS1[c] = s1;
            mS2[c] = s2;
        }
    }

private:
    size_t mChannels = 0;
    T mCoefs[kBiquadNumCoefs] = {};
    T mS1[kMaxChannels] = {};
    T mS2[kMaxChannels] = {};
};

/* Reuses an existing filter, so that new settings can be taken on the audio thread without
 * allocation and without dropping the filter state. */
template <typename T>
void resetBiquad(std::unique_ptr<BiquadFilter<T>>& f, size_t channels) {
    if (f)
        f->setChannels(channels);
    else
        f.reset(new BiquadFilter<T>(channels));
}

template <typename T, typename C>
void resetBiquad(std::unique_ptr<BiquadFilter<T>>& f, size_t channels, const C& coefs) {
    resetBiquad(f, channels);
    f->setCoefficients(coefs);
}

}  // namespace android::audio_utils
