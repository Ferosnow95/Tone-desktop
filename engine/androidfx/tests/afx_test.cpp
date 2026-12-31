/* Host tests for tone_afx. Exit code is the number of failed checks. Build: see run_tests.sh. */
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <complex>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <thread>
#include <vector>

#include "tone_afx.h"

/* Every allocation while processing is counted. On the host malloc, calloc and realloc are wrapped
 * too (linker --wrap); the Windows linker has no such option, so there only operator new is seen. */
static thread_local bool watching = false;
static std::atomic<long> allocations{0};
#ifdef _WIN32
#define RAW_MALLOC malloc
#else
extern "C" {
void* __real_malloc(size_t);
void* __real_calloc(size_t, size_t);
void* __real_realloc(void*, size_t);
void* __wrap_malloc(size_t n) {
    if (watching) ++allocations;
    return __real_malloc(n);
}
void* __wrap_calloc(size_t n, size_t s) {
    if (watching) ++allocations;
    return __real_calloc(n, s);
}
void* __wrap_realloc(void* p, size_t n) {
    if (watching) ++allocations;
    return __real_realloc(p, n);
}
}
#define RAW_MALLOC __real_malloc
#endif
void* operator new(size_t n) {
    if (watching) ++allocations;
    void* p = RAW_MALLOC(n ? n : 1);
    if (!p) std::abort();
    return p;
}
void operator delete(void* p) noexcept { std::free(p); }
void operator delete(void* p, size_t) noexcept { std::free(p); }

static constexpr double kPi = 3.14159265358979323846;
static constexpr int N = TONE_AFX_FRAMES;
static int failures = 0;

static void check(bool ok, const char* what) {
    if (!ok) ++failures;
    std::printf("%s  %s\n", ok ? "ok  " : "FAIL", what);
}

/* a textbook target that AOSP's own algorithm misses: the value must stay where Android has it */
static void known(const char* what, double measured, double android, double tolerance) {
    const bool ok = std::fabs(measured - android) <= tolerance;
    if (!ok) ++failures;
    std::printf("%s  %s: known difference from the textbook, same as Android (%.2f, was %.2f +- %g)\n",
                ok ? "ok  " : "FAIL", what, measured, android, tolerance);
}

static void run(tone_afx* fx, std::vector<float>& io) {
    watching = true;
    for (size_t i = 0; i + 2 * N <= io.size(); i += 2 * N) tone_afx_process(fx, &io[i], N);
    watching = false;
}

static std::vector<float> sine(int rate, double hz, double peak, double seconds, int channels = 3) {
    const size_t frames = static_cast<size_t>(rate * seconds) / N * N;
    std::vector<float> v(2 * frames);
    for (size_t i = 0; i < frames; ++i) {
        const float s = static_cast<float>(peak * std::sin(2 * kPi * hz * i / rate));
        v[2 * i] = (channels & 1) ? s : 0;
        v[2 * i + 1] = (channels & 2) ? s : 0;
    }
    return v;
}

/* RMS in dB of the left channel over the last part */
static double rmsDb(const std::vector<float>& v, double fraction = 0.25) {
    const size_t frames = v.size() / 2, from = static_cast<size_t>(frames * (1 - fraction));
    double sum = 0;
    for (size_t i = from; i < frames; ++i) sum += double(v[2 * i]) * v[2 * i];
    return 10 * std::log10(sum / (frames - from) + 1e-30);
}

static tone_dynamics neutral() {
    tone_dynamics d;
    tone_afx_dynamics_neutral(&d, nullptr);
    d.pre_eq_on = d.mbc_on = d.post_eq_on = 1;
    for (auto& b : d.mbc) b.enabled = 0;
    return d;
}

/* ---- reverb ---- */
static void reverbDecay() {
    const int rate = 48000;
    /* Studio, Hall and Cathedral as Tone's defaults turn them into parameters */
    const struct {
        const char* name;
        int decay, ratio, density, diffusion;
        double android; /* per cent over the decay asked for */
    } rooms[] = {{"small 800 ms", 800, 1000, 600, 700, 21},
                 {"hall 2000 ms", 2000, 1000, 800, 800, 22},
                 {"large 5000 ms", 5000, 1000, 1000, 1000, 64}};
    for (const auto& r : rooms) {
        tone_afx* fx = tone_afx_create(rate);
        tone_reverb p = {0, 0, r.decay, r.ratio, -9000, 0, 0, 0, r.diffusion, r.density};
        tone_afx_set_reverb(fx, &p, 1);
        std::vector<float> lead(2 * N * 200, 0.0f);
        run(fx, lead);
        std::vector<float> io(2 * (size_t(rate) * 8 / N * N), 0.0f);
        io[0] = io[1] = 0.9f;
        run(fx, io);
        const size_t frames = io.size() / 2;
        std::vector<double> energy(frames + 1, 0);
        for (size_t i = frames; i-- > 1;) /* frame 0 is the dry impulse */
            energy[i] = energy[i + 1] + double(io[2 * i]) * io[2 * i] + double(io[2 * i + 1]) * io[2 * i + 1];
        double t5 = -1, t35 = -1;
        for (size_t i = 1; i < frames; ++i) {
            const double db = 10 * std::log10(energy[i] / energy[1] + 1e-30);
            if (t5 < 0 && db <= -5) t5 = double(i) / rate;
            if (t35 < 0 && db <= -35) t35 = double(i) / rate;
        }
        const double rt60 = (t35 - t5) * 2000;
        char msg[160];
        std::snprintf(msg, sizeof msg, "reverb %s: measured RT60 %.0f ms (%+.0f %%)", r.name, rt60,
                      100 * (rt60 / r.decay - 1));
        known(msg, 100 * (rt60 / r.decay - 1), r.android, 3);
        tone_afx_destroy(fx);
    }
}

/* the first echo must come later by the reverb delay */
static void preDelay() {
    int first[2];
    for (int k = 0; k < 2; ++k) {
        tone_afx* fx = tone_afx_create(48000);
        tone_reverb p = {0, 0, 1500, 1000, 0, 0, 0, k * 50, 800, 800};
        tone_afx_set_reverb(fx, &p, 1);
        std::vector<float> lead(2 * N * 200, 0.0f);
        run(fx, lead);
        std::vector<float> io(2 * N * 100, 0.0f);
        io[0] = io[1] = 0.9f;
        run(fx, io);
        size_t i = 1;
        while (i < io.size() / 2 && std::fabs(io[2 * i]) < 1e-4f) ++i;
        first[k] = static_cast<int>(i);
        tone_afx_destroy(fx);
    }
    char msg[120];
    std::snprintf(msg, sizeof msg, "reverb delay of 50 ms moves the first echo by %d frames", first[1] - first[0]);
    check(std::abs(first[1] - first[0] - 2400) <= 8, msg);
}

/* ---- virtualizer ---- */
static void virtualizer() {
    const int rate = 48000;
    tone_afx* fx = tone_afx_create(rate);
    tone_afx_set_virtualizer(fx, 1, 1000);
    std::vector<float> lead(2 * N * 200, 0.0f);
    run(fx, lead);
    std::vector<float> io(2 * N * 64, 0.0f);
    io[0] = 0.5f; /* left only */
    run(fx, io);
    const size_t frames = io.size() / 2;
    double lo = 1e9, hi = -1e9, cross = 0;
    for (double hz : {200.0, 400.0, 800.0, 1600.0, 3200.0, 6400.0}) {
        auto response = [&](int c, double f) {
            std::complex<double> h = 0;
            for (size_t i = 0; i < frames; ++i)
                h += double(io[2 * i + c]) * std::polar(1.0, -2 * kPi * f * i / rate);
            return h / 0.5;
        };
        const auto l = response(0, hz), r = response(1, hz);
        /* interaural group delay from the phase slope */
        const auto x = response(1, hz + 2) / response(0, hz + 2) * std::conj(r / l);
        const double us = -std::arg(x) / (2 * kPi * 2) * 1e6;
        const double ild = 20 * std::log10(std::abs(r) / std::abs(l));
        std::printf("      %5.0f Hz: left %+.1f dB, right %+.1f dB, difference %+.1f dB, delay %+.0f us\n", hz,
                    20 * std::log10(std::abs(l)), 20 * std::log10(std::abs(r)), ild, us);
        lo = std::min(lo, us);
        hi = std::max(hi, us);
        cross = std::max(cross, std::abs(r));
    }
    char msg[160];
    std::snprintf(msg, sizeof msg, "virtualizer crosses one ear into the other with a delay that varies by %.0f us",
                  hi - lo);
    check(cross > 0.05 && hi - lo > 50, msg);
    tone_afx_destroy(fx);
}

/* ---- dynamics ---- */
static void flatness() {
    for (int rate : {44100, 48000, 88200, 96000, 176400, 192000}) {
        tone_afx* fx = tone_afx_create(rate);
        tone_dynamics d = neutral();
        tone_afx_set_dynamics(fx, &d, 1);
        double worst = 0;
        for (double hz : {30.0, 60.0, 100.0, 440.0, 1000.0, 3000.0, 8000.0, 15000.0, 18000.0}) {
            auto io = sine(rate, hz, 0.25, 1.0);
            const double before = rmsDb(io, 0.5);
            run(fx, io);
            worst = std::max(worst, std::fabs(rmsDb(io, 0.5) - before));
        }
        /* delay, from an impulse */
        std::vector<float> io(2 * N * 64, 0.0f);
        tone_afx_reset(fx);
        io[2 * 1000] = 1.0f;
        run(fx, io);
        size_t at = 0;
        for (size_t i = 0; i < io.size() / 2; ++i)
            if (std::fabs(io[2 * i]) > std::fabs(io[2 * at])) at = i;
        const int delay = int(at) - 1000;
        char msg[160];
        std::snprintf(msg, sizeof msg, "neutral dynamics at %d Hz: within %.3f dB, delay %d frames (%.1f ms), reported %d",
                      rate, worst, delay, 1000.0 * delay / rate, tone_afx_latency_frames(fx));
        check(worst <= 0.5 && delay == tone_afx_latency_frames(fx), msg);
        tone_afx_destroy(fx);
    }
}

static void compressor() {
    const int rate = 48000;
    /* a tone inside each of Tone's four bands. Band 0 is only the two lowest bins of the 512 point block,
     * so a second tone between those two is measured as well. */
    const double hz[5] = {93.75, 468.75, 2812.5, 9375.0, 46.875};
    const int bandOf[5] = {0, 1, 2, 3, 0};
    for (int t = 0; t < 5; ++t) {
        const int b = bandOf[t];
        double worst = 0;
        for (double inDb : {-48.0, -36.0, -24.0, -12.0, -6.0}) {
            tone_afx* fx = tone_afx_create(rate);
            tone_dynamics d = neutral();
            d.mbc[b] = {1, d.mbc[b].cutoff_hz, 10, 100, 4, -30, 0, -90, 1, 2, 3};
            tone_afx_set_dynamics(fx, &d, 1);
            auto io = sine(rate, hz[t], std::pow(10, inDb / 20) * std::sqrt(2.0), 2.0);
            run(fx, io);
            const double x = inDb + 2;
            /* the pre gain only drives the detector: what is applied is the curve's gain plus the post gain */
            const double expected = inDb + ((x <= -30 ? x : -30 + (x + 30) / 4) - x) + 3;
            worst = std::max(worst, std::fabs(rmsDb(io) - expected));
            tone_afx_destroy(fx);
        }
        char msg[160];
        std::snprintf(msg, sizeof msg, "compressor band %d (%.0f Hz): static curve within %.2f dB", b, hz[t], worst);
        if (b == 0)
            /* two FFT bins wide at 48 kHz, so a low tone leaks into the next band */
            known(msg, worst, t == 0 ? 3.49 : 2.69, 0.5);
        else
            check(worst <= 1.0, msg);
    }
}

static void limiter() {
    const int rate = 48000;
    double worst = 0, peak = 0;
    for (double inDb : {-6.0, 0.0, 3.0, 9.0}) {
        tone_afx* fx = tone_afx_create(rate);
        tone_dynamics d = neutral();
        d.limiter_on = 1;
        tone_afx_set_dynamics(fx, &d, 1);
        auto io = sine(rate, 937.5, std::pow(10, inDb / 20) * std::sqrt(2.0), 2.0);
        run(fx, io);
        const double want = inDb <= -2 ? inDb : -2 + (inDb + 2) / 12.0;
        worst = std::max(worst, rmsDb(io) - want);
        for (size_t i = io.size() / 2; i < io.size(); ++i) peak = std::max<double>(peak, std::fabs(io[i]));
        std::printf("      limiter: in %+.0f dB RMS, out %+.2f dB RMS\n", inDb, rmsDb(io));
        tone_afx_destroy(fx);
    }
    char msg[200];
    std::snprintf(msg, sizeof msg,
                  "limiter holds its RMS ceiling (-2 dB, 12:1) within %.2f dB; highest sample %+.2f dBFS", worst,
                  20 * std::log10(peak));
    check(worst <= 0.5, msg);
}

static void loudness() {
    const int rate = 48000;
    tone_afx* fx = tone_afx_create(rate);
    tone_afx_set_loudness(fx, 1, 600);
    auto io = sine(rate, 440, 0.01, 1.0);
    const double before = rmsDb(io);
    run(fx, io);
    char msg[120];
    std::snprintf(msg, sizeof msg, "loudness 600 mB raises a quiet tone by %.2f dB", rmsDb(io) - before);
    check(std::fabs(rmsDb(io) - before - 6) < 0.2, msg);
    tone_afx_destroy(fx);
}

/* ---- clicks ---- */
/* the largest second difference, which a step or a jump in slope drives far above that of the tone */
static double roughness(const std::vector<float>& v, size_t from, size_t to) {
    double m = 0;
    for (size_t i = std::max<size_t>(from, 2); i < to; ++i)
        for (int c = 0; c < 2; ++c)
            m = std::max<double>(m, std::fabs(v[2 * i + c] - 2 * v[2 * (i - 1) + c] + v[2 * (i - 2) + c]));
    return m;
}

struct Change {
    const char* name;
    void (*before)(tone_afx*);
    void (*after)(tone_afx*);
};

static tone_reverb room(int decay, int level, int delay) { return {-200, -600, decay, 900, 0, 0, level, delay, 900, 900}; }

static void clicks() {
    const int rate = 48000;
    static const Change changes[] = {
            {"reverb on", nullptr, [](tone_afx* f) { auto p = room(1500, -600, 10); tone_afx_set_reverb(f, &p, 1); }},
            {"reverb off", [](tone_afx* f) { auto p = room(1500, -600, 10); tone_afx_set_reverb(f, &p, 1); },
             [](tone_afx* f) { tone_afx_set_reverb(f, nullptr, 0); }},
            {"reverb parameters", [](tone_afx* f) { auto p = room(1500, -600, 10); tone_afx_set_reverb(f, &p, 1); },
             [](tone_afx* f) { tone_reverb p = {-600, -2000, 4000, 500, 0, 0, -1500, 40, 500, 400}; tone_afx_set_reverb(f, &p, 1); }},
            {"loudness on", nullptr, [](tone_afx* f) { tone_afx_set_loudness(f, 1, 900); }},
            {"loudness off", [](tone_afx* f) { tone_afx_set_loudness(f, 1, 900); },
             [](tone_afx* f) { tone_afx_set_loudness(f, 0, 900); }},
            {"loudness gain", [](tone_afx* f) { tone_afx_set_loudness(f, 1, 100); },
             [](tone_afx* f) { tone_afx_set_loudness(f, 1, 900); }},
            {"virtualizer on", nullptr, [](tone_afx* f) { tone_afx_set_virtualizer(f, 1, 800); }},
            {"virtualizer off", [](tone_afx* f) { tone_afx_set_virtualizer(f, 1, 800); },
             [](tone_afx* f) { tone_afx_set_virtualizer(f, 0, 800); }},
            {"virtualizer strength", [](tone_afx* f) { tone_afx_set_virtualizer(f, 1, 200); },
             [](tone_afx* f) { tone_afx_set_virtualizer(f, 1, 1000); }},
            {"dynamics on", nullptr, [](tone_afx* f) { auto d = neutral(); d.input_gain_db[0] = d.input_gain_db[1] = -6; tone_afx_set_dynamics(f, &d, 1); }},
            {"dynamics off", [](tone_afx* f) { auto d = neutral(); tone_afx_set_dynamics(f, &d, 1); },
             [](tone_afx* f) { tone_afx_set_dynamics(f, nullptr, 0); }},
            {"dynamics parameters", [](tone_afx* f) { auto d = neutral(); tone_afx_set_dynamics(f, &d, 1); },
             [](tone_afx* f) {
                 auto d = neutral();
                 d.input_gain_db[0] = d.input_gain_db[1] = -12;
                 for (int i = 0; i < TONE_AFX_EQ_BANDS; ++i) d.pre_gain_db[i] = d.post_gain_db[i] = 6;
                 d.mbc[1] = {1, 1000, 10, 100, 4, -30, 6, -90, 1, 0, 6};
                 d.limiter_on = 1;
                 tone_afx_set_dynamics(f, &d, 1);
             }},
    };
    for (const auto& c : changes) {
        double worst = 0;
        /* several phases of the tone and of the block grid */
        for (double hz : {220.0, 331.0, 443.0}) {
            tone_afx* fx = tone_afx_create(rate);
            if (c.before) c.before(fx);
            auto a = sine(rate, hz, 0.2, 4.0);
            const size_t half = a.size() / 2 / (2 * N) * 2 * N;
            std::vector<float> first(a.begin(), a.begin() + half), second(a.begin() + half, a.end());
            run(fx, first);
            c.after(fx);
            run(fx, second);
            const size_t f1 = first.size() / 2, f2 = second.size() / 2;
            std::vector<float> all = first;
            all.insert(all.end(), second.begin(), second.end());
            const double steady = std::max(roughness(all, f1 - rate / 4, f1), roughness(all, f1 + f2 - rate / 4, f1 + f2));
            worst = std::max(worst, roughness(all, f1, f1 + rate / 2) / std::max(steady, 1e-9));
            tone_afx_destroy(fx);
        }
        char msg[160];
        std::snprintf(msg, sizeof msg, "no click: %s (%.2f times the steady tone's)", c.name, worst);
        check(worst <= 3.0, msg);
    }
}

/* ---- everything at once ---- */
static void everything(tone_afx* fx, int step) {
    tone_reverb p = room(500 + (step % 7) * 900, -300 - (step % 5) * 400, step % 90);
    tone_afx_set_reverb(fx, &p, step % 11 != 3);
    tone_afx_set_loudness(fx, step % 13 != 5, (step % 10) * 100);
    tone_afx_set_virtualizer(fx, step % 7 != 2, (step % 11) * 100);
    tone_dynamics d = neutral();
    d.input_gain_db[0] = static_cast<float>(step % 30) - 15;
    for (int i = 0; i < TONE_AFX_EQ_BANDS; ++i) d.pre_gain_db[i] = static_cast<float>((step + i) % 24) - 12;
    for (int b = 0; b < 4; ++b) d.mbc[b] = {1, d.mbc[b].cutoff_hz, 3, 120, 5, -36, 10, -75, 2, 0, 12};
    d.limiter_on = step % 2;
    tone_afx_set_dynamics(fx, &d, step % 17 != 9);
    if (step % 23 == 22) tone_afx_reset(fx);
}

static void robustness() {
    for (int rate : {44100, 48000, 96000, 192000}) {
        tone_afx* fx = tone_afx_create(rate);
        const int seconds = rate == 48000 ? 60 : 6;
        bool finite = true;
        double biggest = 0;
        uint32_t seed = 1;
        float block[2 * N];
        everything(fx, 0);
        for (long n = 0; n < long(rate) * seconds / N; ++n) {
            const long second = n * N / rate;
            for (int i = 0; i < 2 * N; ++i) {
                seed = seed * 1664525u + 1013904223u;
                const float noise = static_cast<int32_t>(seed) / 2147483648.0f;
                block[i] = second % 4 == 0 ? 0.0f : second % 4 == 1 ? noise : second % 4 == 2 ? (noise > 0 ? 1.0f : -1.0f) : noise * 0.1f;
            }
            if (n % 40 == 0) everything(fx, static_cast<int>(n / 40));
            watching = true;
            tone_afx_process(fx, block, N);
            watching = false;
            for (float v : block) {
                finite &= std::isfinite(v) != 0;
                biggest = std::max<double>(biggest, std::fabs(v));
            }
        }
        char msg[160];
        std::snprintf(msg, sizeof msg, "%d Hz, %d s with changing settings: finite, largest sample %.1f", rate, seconds, biggest);
        check(finite && biggest < 64, msg);
        tone_afx_destroy(fx);
    }
}

static void threaded() {
    tone_afx* fx = tone_afx_create(48000);
    std::atomic<bool> stop{false};
    std::thread control([&] {
        for (int step = 0; !stop; ++step) everything(fx, step);
    });
    auto io = sine(48000, 440, 0.3, 10.0);
    run(fx, io);
    stop = true;
    control.join();
    bool finite = true;
    for (float v : io) finite &= std::isfinite(v) != 0;
    check(finite, "setters on another thread while processing");
    tone_afx_destroy(fx);
}

static void cpu() {
    const int rate = 48000;
    static const char* names[] = {"reverb", "loudness", "virtualizer", "dynamics", "all four"};
    for (int which = 0; which < 5; ++which) {
        tone_afx* fx = tone_afx_create(rate);
        everything(fx, 1);
        if (which != 4) {
            if (which != 0) tone_afx_set_reverb(fx, nullptr, 0);
            if (which != 1) tone_afx_set_loudness(fx, 0, 600);
            if (which != 2) tone_afx_set_virtualizer(fx, 0, 800);
            if (which != 3) tone_afx_set_dynamics(fx, nullptr, 0);
        }
        auto lead = sine(rate, 440, 0.3, 1.0);
        run(fx, lead);
        auto io = sine(rate, 440, 0.3, 30.0);
        const auto t0 = std::chrono::steady_clock::now();
        run(fx, io);
        const double s = std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count();
        std::printf("      CPU at 48 kHz, %-12s %.2f %% of one core\n", names[which], 100 * s / 30);
        tone_afx_destroy(fx);
    }
}

int main() {
    check(tone_afx_create(4000) == nullptr, "rate out of range is refused");
    reverbDecay();
    preDelay();
    virtualizer();
    flatness();
    compressor();
    limiter();
    loudness();
    clicks();
    robustness();
    threaded();
    cpu();
    char msg[80];
    std::snprintf(msg, sizeof msg, "no allocation while processing (%ld seen)", allocations.load());
    check(allocations.load() == 0, msg);
    std::printf("%d failed\n", failures);
    return failures;
}
