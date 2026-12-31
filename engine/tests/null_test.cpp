// Null test for DfxDsp: how far is its output from its input? With power on and everything neutral it is only
// reported. As the engine runs it (power off and equalizer off) the output must equal the input bit for bit
// whatever the other settings are, or the test fails. With the equalizer on, DfxDsp's gain and balance still act
// while it is bypassed; that is only reported. Console program, no audio device.
#include "DfxDsp.h"

#include <windows.h>

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>

namespace {

constexpr int kBlock = 480;
constexpr int kMaxLag = 4096;

double Db(double v) { return v <= 1e-9 ? -180.0 : 20.0 * std::log10(v); }

std::vector<float> Pink(int frames)
{
    std::vector<float> out(size_t(frames) * 2);
    double b[2][3] = {};
    unsigned seed = 1;
    double sum = 0;
    for (size_t i = 0; i < out.size(); i++) {
        seed = seed * 1664525u + 1013904223u;
        const double white = double(seed >> 8) / double(1 << 23) - 1.0;
        double* s = b[i & 1];
        s[0] = 0.99765 * s[0] + white * 0.0990460;
        s[1] = 0.96300 * s[1] + white * 0.2965164;
        s[2] = 0.57000 * s[2] + white * 1.0526913;
        const double v = s[0] + s[1] + s[2] + white * 0.1848;
        out[i] = float(v);
        sum += v * v;
    }
    const double scale = std::pow(10.0, -12.0 / 20.0) / std::sqrt(sum / out.size());
    for (float& v : out) v = float(std::clamp(v * scale, -1.0, 1.0));
    return out;
}

std::vector<float> Sine(int frames, int rate)
{
    std::vector<float> out(size_t(frames) * 2);
    const double amp = std::pow(10.0, -1.0 / 20.0);
    for (int f = 0; f < frames; f++) {
        const float v = float(amp * std::sin(2.0 * 3.141592653589793 * 997.0 * f / rate));
        out[2 * f] = out[2 * f + 1] = v;
    }
    return out;
}

bool Run(int rate, bool power, bool eq, bool pink)
{
    DfxDsp dsp;
    dsp.powerOn(power);
    for (int e = 0; e < DfxDsp::NumEffects; e++) dsp.setEffectValue(static_cast<DfxDsp::Effect>(e), power ? 0.0f : 0.8f);
    dsp.eqOn(eq);
    if (!power) dsp.setNumBands(31);
    for (int b = 0; b < dsp.getNumEqBands(); b++) dsp.setEqBandBoostCut(b, power ? 0.0f : 6.0f);
    dsp.setMasterGain(power ? 0.0f : -6.0f);
    dsp.setBalance(power ? 0.0f : 3.0f);
    dsp.setSignalFormat(32, 2, rate, 32);

    const int frames = rate * 3 / kBlock * kBlock;
    const std::vector<float> in = pink ? Pink(frames) : Sine(frames, rate);
    std::vector<float> out = in;
    for (int at = 0; at < frames; at += kBlock) {
        short* p = reinterpret_cast<short*>(out.data() + size_t(at) * 2);
        dsp.processAudio(p, p, kBlock, 0);
    }

    // The first second is left out so that any start-up ramp has ended.
    const int from = rate, to = frames - kMaxLag;
    double max_diff = 0;
    for (int i = from * 2; i < to * 2; i++) max_diff = std::max(max_diff, std::fabs(double(out[i]) - in[i]));
    double best = 1e30;
    int best_lag = 0;
    double ref = 0;
    for (int i = from * 2; i < to * 2; i++) ref += double(in[i]) * in[i];
    for (int lag = 0; lag < kMaxLag; lag++) {
        double e = 0;
        for (int i = from * 2; i < to * 2 && e < best; i++) {
            const double d = double(out[i + lag * 2]) - in[i];
            e += d * d;
        }
        if (e < best) {
            best = e;
            best_lag = lag;
        }
    }
    double worst_at_lag = 0;
    for (int i = from * 2; i < to * 2; i++) worst_at_lag = std::max(worst_at_lag, std::fabs(double(out[i + best_lag * 2]) - in[i]));
    std::printf("power=%d eq=%d %-5s %6d Hz: max diff %8.2f dBFS, best lag %4d: residual %8.2f dB rel, peak %8.2f dBFS\n",
                power, eq, pink ? "pink" : "sine", rate, Db(max_diff), best_lag, Db(std::sqrt(best / ref)), Db(worst_at_lag));
    std::fflush(stdout);
    return power || eq || std::memcmp(out.data(), in.data(), in.size() * sizeof(float)) == 0;
}

}  // namespace

int main()
{
    // A failure inside DfxDsp can open a message box, which nobody can close on a build machine.
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
    bool exact = true;
    for (int power = 1; power >= 0; power--)
        for (int eq = 1; eq >= 0; eq--)
            for (int rate : {44100, 48000, 96000})
                for (int pink = 1; pink >= 0; pink--) exact = Run(rate, power != 0, eq != 0, pink != 0) && exact;
    std::printf("%s: bypassed DfxDsp with its equalizer off is %sbit exact\n", exact ? "PASS" : "FAIL", exact ? "" : "NOT ");
    return exact ? 0 : 1;
}
