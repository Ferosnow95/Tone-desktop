// A cascade of biquads over interleaved stereo float, with its own list per channel (BiquadBank.kt). Built on the
// control side, run on the audio thread; Process does not allocate. Coefficients are b0, b1, b2, a1, a2.
#pragma once

#include <vector>

namespace tone {

class BiquadBank {
public:
    BiquadBank() = default;
    BiquadBank(const double* left, int left_count, const double* right, int right_count)
        : left_(left, left_count), right_(right, right_count)
    {
    }

    // Takes over the signal history of old so that a changed setting continues smoothly.
    void Carry(const BiquadBank& old)
    {
        left_.Carry(old.left_);
        right_.Carry(old.right_);
    }

    void Process(float* buf, int frames)
    {
        left_.Process(buf, frames, 0);
        right_.Process(buf, frames, 1);
    }

private:
    struct Channel {
        Channel() = default;
        Channel(const double* k, int count) : n(count), c(k, k + count * 5), z(size_t(count) * 4) {}

        int n = 0;
        std::vector<double> c;
        std::vector<double> z;  // x1, x2, y1, y2 per section

        void Carry(const Channel& old)
        {
            if (old.n != n) return;
            for (size_t i = 0; i < z.size(); i++) z[i] = old.z[i];
        }

        void Process(float* buf, int frames, int offset)
        {
            for (int s = 0; s < n; s++) {
                const double b0 = c[s * 5], b1 = c[s * 5 + 1], b2 = c[s * 5 + 2], a1 = c[s * 5 + 3], a2 = c[s * 5 + 4];
                double x1 = z[s * 4], x2 = z[s * 4 + 1], y1 = z[s * 4 + 2], y2 = z[s * 4 + 3];
                int i = offset;
                for (int f = 0; f < frames; f++) {
                    const double x = buf[i];
                    double y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                    // also clears denormals and anything not finite
                    if (!(y > 1e-25 || y < -1e-25) || y > 1e6 || y < -1e6) y = 0.0;
                    x2 = x1;
                    x1 = x > -1e6 && x < 1e6 ? x : 0.0;
                    y2 = y1;
                    y1 = y;
                    buf[i] = float(y);
                    i += 2;
                }
                z[s * 4] = x1;
                z[s * 4 + 1] = x2;
                z[s * 4 + 2] = y1;
                z[s * 4 + 3] = y2;
            }
        }
    };

    Channel left_, right_;
};

}  // namespace tone
