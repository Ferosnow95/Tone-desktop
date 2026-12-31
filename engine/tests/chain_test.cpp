// Checks of the audio chain (engine/ToneEngine/src/chain) with the real jamesdsp library.
// Linux: chain_test <libjamesdsp.so> <assets folder>. Windows: jamesdsp.dll beside the program.
#include "chain.h"
#include "graphic_eq.h"
#include "spectrum.h"

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <new>
#include <sstream>
#include <string>
#include <thread>
#include <vector>

#ifdef _WIN32
#include "jdsp_loader.h"
#else
#include <dlfcn.h>
#endif

// ---------------------------------------------------------------- allocation counter

static thread_local bool t_audio = false;
static std::atomic<long> g_audio_allocations{0};
static void Counted()
{
    if (t_audio) g_audio_allocations++;
}

#ifdef __GLIBC__
// These also take the calls made by libjamesdsp.so.
extern "C" {
void* __libc_malloc(size_t);
void* __libc_calloc(size_t, size_t);
void* __libc_realloc(void*, size_t);
void __libc_free(void*);
void* __libc_memalign(size_t, size_t);
void* malloc(size_t n) noexcept { Counted(); return __libc_malloc(n); }
void* calloc(size_t n, size_t s) noexcept { Counted(); return __libc_calloc(n, s); }
void* realloc(void* p, size_t n) noexcept { Counted(); return __libc_realloc(p, n); }
void free(void* p) noexcept { if (p) Counted(); __libc_free(p); }
void* memalign(size_t a, size_t n) noexcept { Counted(); return __libc_memalign(a, n); }
void* aligned_alloc(size_t a, size_t n) noexcept { Counted(); return __libc_memalign(a, n); }
int posix_memalign(void** p, size_t a, size_t n) noexcept { Counted(); *p = __libc_memalign(a, n); return *p ? 0 : 12; }
}
#else
void* operator new(size_t n)
{
    Counted();
    if (void* p = std::malloc(n ? n : 1)) return p;
    throw std::bad_alloc();
}
void* operator new[](size_t n) { return operator new(n); }
void operator delete(void* p) noexcept
{
    if (p) Counted();
    std::free(p);
}
void operator delete[](void* p) noexcept { operator delete(p); }
void operator delete(void* p, size_t) noexcept { operator delete(p); }
void operator delete[](void* p, size_t) noexcept { operator delete(p); }
#endif

// ---------------------------------------------------------------- helpers

using tone::Chain;
using tone::JdspApi;
constexpr int kDelay = tone::kChainBlock;
constexpr double kPi = 3.141592653589793;

static int g_failures = 0;
static void Check(bool ok, const char* what, const std::string& detail = "")
{
    std::printf("  %s %s %s\n", ok ? "ok  " : "FAIL", what, detail.c_str());
    std::fflush(stdout);
    if (!ok) g_failures++;
}
static std::string F(const char* format, double a, double b = 0, double c = 0)
{
    char text[200];
    std::snprintf(text, sizeof(text), format, a, b, c);
    return text;
}

static std::string g_assets;

static const JdspApi* Load(const char* library)
{
#ifdef _WIN32
    (void)library;
    return tone::LoadJdsp();
#else
    static JdspApi api;
    void* so = dlopen(library, RTLD_NOW);
    if (!so) {
        std::printf("%s\n", dlerror());
        return nullptr;
    }
#define RESOLVE(name)                                                                \
    api.name = reinterpret_cast<decltype(api.name)>(dlsym(so, "tone_jdsp_" #name)); \
    if (!api.name) return nullptr;
    TONE_JDSP_FUNCTIONS(RESOLVE)
#undef RESOLVE
    return &api;
#endif
}

static std::string ReadText(const std::string& path)
{
    std::ifstream file(path, std::ios::binary);
    std::ostringstream text;
    text << file.rdbuf();
    return text.str();
}

static void Run(Chain& chain, float* data, int frames, int channels, int rate)
{
    t_audio = true;
    chain.Process(data, frames, channels, rate);
    t_audio = false;
}

static std::vector<float> Signal(int frames, int channels, float amp, double hz, int rate)
{
    std::vector<float> s(size_t(frames) * channels);
    for (int f = 0; f < frames; f++)
        for (int c = 0; c < channels; c++)
            s[size_t(f) * channels + c] = amp * float(std::sin(2 * kPi * hz * (c + 1) * f / rate));
    return s;
}

// Feeds data in callbacks of the given sizes (cycled, or random when empty) and returns what came out.
static std::vector<float> Feed(Chain& chain, std::vector<float> data, int channels, int rate, int fixed = 0)
{
    const int frames = int(data.size()) / channels;
    unsigned seed = 5;
    for (int at = 0; at < frames;) {
        seed = seed * 1103515245u + 12345u;
        int n = fixed ? fixed : 1 + int((seed >> 8) % 5000);
        n = std::min(n, frames - at);
        Run(chain, data.data() + size_t(at) * channels, n, channels, rate);
        at += n;
    }
    return data;
}

static double DelayedError(const std::vector<float>& in, const std::vector<float>& out, int channels, int from_frame,
                           int delay = kDelay)
{
    double worst = 0;
    for (size_t i = size_t(std::max(from_frame, delay)) * channels; i < out.size(); i++)
        worst = std::max(worst, std::fabs(double(out[i]) - in[i - size_t(delay) * channels]));
    return worst;
}

static double MaxStep(const std::vector<float>& s, int channels, size_t from_frame = 1)
{
    double worst = 0;
    for (size_t i = from_frame * channels; i < s.size(); i++)
        worst = std::max(worst, std::fabs(double(s[i]) - s[i - channels]));
    return worst;
}

static bool WaitReady(Chain& chain, int rate)
{
    for (int i = 0; i < 1000; i++) {
        const tone::ChainStatus s = chain.Status();
        if (s.engine_ready && s.rate == rate) return true;
        std::this_thread::sleep_for(std::chrono::milliseconds(5));
    }
    return false;
}

template <typename Fn>
static int Engine(Chain& chain, Fn&& fn)
{
    return chain.WithEngine(0, [&](const JdspApi& a, ToneJdsp* e) { return int(fn(a, e)); });
}

static std::vector<float> ImpulseResponse(int frames)
{
    std::vector<float> ir(size_t(frames) * 2, 0.0f);
    unsigned seed = 3;
    for (size_t i = 0; i < ir.size(); i++) {
        seed = seed * 1103515245u + 12345u;
        const double noise = ((seed >> 8) & 0xffff) / 32768.0 - 1.0;
        ir[i] = float(0.01 * noise * std::exp(-6.0 * double(i / 2) / frames));
    }
    ir[0] = ir[1] = 1.0f;
    return ir;
}

// The effects someone would normally have on; heavy adds everything else that costs time.
static void Everything(Chain& chain, int rate, bool heavy)
{
    const int count = heavy ? tone::kChainMaxFilters : 10;
    std::vector<double> k;
    for (int i = 0; i < count; i++) {
        // a mild peaking filter
        const double w = 2 * kPi * (40.0 * std::pow(400.0, double(i) / count)) / rate, alpha = std::sin(w) / 2.8;
        const double g = std::pow(10.0, (i % 2 ? 1.0 : -1.0) / 40.0), a0 = 1 + alpha / g;
        for (double v : {(1 + alpha * g) / a0, -2 * std::cos(w) / a0, (1 - alpha * g) / a0, -2 * std::cos(w) / a0, (1 - alpha / g) / a0})
            k.push_back(v);
    }
    chain.SetFilters(k.data(), count, k.data(), count);
    chain.SetGain(-3, -3);
    // the session effects, all four
    const tone_reverb room = {-200, -600, 2000, 800, -9000, 0, -600, 20, 800, 800};
    chain.SetSessionReverb(&room, true);
    chain.SetSessionVirtualizer(true, 800);
    chain.SetSessionLoudness(true, 300);
    tone_dynamics dynamics;
    tone_afx_dynamics_neutral(&dynamics, nullptr);
    dynamics.limiter_on = 1;
    chain.SetSessionDynamics(&dynamics, true);

    const std::vector<float> ir = ImpulseResponse(heavy ? rate * 2 : rate / 5);
    const double compander[14] = {95, 200, 400, 800, 1600, 3400, 7500, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1};
    Engine(chain, [&](const JdspApi& a, ToneJdsp* e) {
        a.set_limiter(e, -1.0f, 60.0f);
        a.set_limiter_true_peak(e, 1);
        a.set_graphic_eq(e, 1, "GraphicEQ: 20 2; 100 1; 1000 -1; 10000 1; 20000 0");
        a.set_convolver(e, 1, ir.data(), int(ir.size()), 2, int(ir.size() / 2));
        a.set_crossfeed(e, 1, 0, 0, 0);
        a.set_reverb(e, 1, 5);
        a.set_stereo_enhancement(e, 1, 60);
        a.set_vacuum_tube(e, 1, 3);
        a.set_virtual_bass(e, 1, 0.5f, 85);
        // the compander's analysis window adds about 40 ms of its own, so it is not part of the usual set
        if (heavy) a.set_compander(e, 1, 0.22f, 2, 0, compander, 14);
        a.set_dynamic_loudness(e, 1, 80, 1);
        a.set_dynamic_loudness_volume_attenuation(e, 20);
        a.set_ear_safety(e, 1, 1, 1, 100, 82);
        if (heavy) {
            const char* scripts[] = {"depthsurround.eel", "stftDenoise.eel", "hadamVerb.eel", "air.eel"};
            for (int slot = 0; slot < 4; slot++) {
                const std::string text = ReadText(g_assets + "/Liveprog/" + scripts[slot]);
                int32_t code = 0;
                char error[256];
                if (!text.empty()) a.set_liveprog(e, slot, 1, text.c_str(), &code, error, sizeof(error));
                if (code <= 0) std::printf("       script %s not loaded (code %d, %zu bytes)\n", scripts[slot], code, text.size());
            }
        }
        return 0;
    });
}

// ---------------------------------------------------------------- tests

static void Transparency(const JdspApi* api)
{
    std::printf("idle chain\n");
    const std::vector<float> in = Signal(48000 * 3, 2, 0.5f, 220, 48000);
    {
        Chain chain(nullptr);
        const std::vector<float> out = Feed(chain, in, 2, 48000);
        Check(DelayedError(in, out, 2, 0) == 0, "no engine: random callback sizes give the input 256 frames later, bit for bit");
        Check(chain.Status().engine_error == tone::ChainEngineError::Missing, "no engine: status says it is missing");
    }
    {
        Chain chain(api);
        chain.SetTruePeak(false);
        const std::vector<float> out = Feed(chain, in, 2, 48000);
        const double e = DelayedError(in, out, 2, 4800);
        Check(e < 1e-4, "engine with everything off, limiter look-ahead off: input 256 frames later", F("(max error %.2e)", e));
        chain.SetTruePeak(true);
        const std::vector<float> ahead = Feed(chain, in, 2, 48000);
        const int delay = chain.Status().delay_frames;
        const double a = DelayedError(in, ahead, 2, 4800, delay);
        Check(delay == kDelay + 144 && a < 1e-4, "with the look-ahead: 3 ms more, and the status says so",
              F("(%.0f frames, max error %.2e)", delay, a));
        chain.SetGain(-6, -6);
        chain.SetPower(false);
        const std::vector<float> off = Feed(chain, in, 2, 48000);
        const double x = DelayedError(in, off, 2, 4800);
        Check(x == 0, "power off: bit exact after the fade", F("(max error %.2e)", x));
    }
    for (int channels : {1, 6}) {
        Chain chain(api);
        const std::vector<float> many = Signal(48000, channels, 0.4f, 100, 48000);
        const std::vector<float> out = Feed(chain, many, channels, 48000);
        const double e = DelayedError(many, out, channels, 4800, chain.Status().delay_frames);
        Check(e < 1e-4, channels == 1 ? "mono stays in step" : "6 channels stay in step", F("(max error %.2e)", e));
    }
    {
        Chain chain(api);
        const double half[5] = {0.5, 0, 0, 0, 0};
        chain.SetFilters(half, 1, half, 1);
        chain.SetGain(-6.0206f, -6.0206f);
        const std::vector<float> out = Feed(chain, in, 2, 48000);
        float peak = 0;
        for (size_t i = out.size() / 2; i < out.size(); i++) peak = std::max(peak, std::fabs(out[i]));
        Check(std::fabs(peak - 0.125f) < 0.001f, "preamp and a filter are applied", F("(peak %.4f, want 0.125)", peak));
    }
}

static void RateSwitch(const JdspApi* api)
{
    std::printf("rate switch 48 -> 44.1 -> 96 kHz\n");
    Chain chain(api);
    std::vector<float> in, out;
    double phase = 0;
    uint32_t generation = chain.Status().generation;
    for (int rate : {48000, 44100, 96000}) {
        // one half while the new engine is being built, one half with it
        for (int half = 0; half < 2; half++) {
            std::vector<float> part(size_t(rate) / 2 * 2);
            for (size_t f = 0; f < part.size() / 2; f++, phase += 2 * kPi * 200 / 48000.0)
                part[2 * f] = part[2 * f + 1] = 0.5f * float(std::sin(phase));
            std::vector<float> done = Feed(chain, part, 2, rate, 441);
            in.insert(in.end(), part.begin(), part.end());
            out.insert(out.end(), done.begin(), done.end());
            if (half == 0) Check(WaitReady(chain, rate), "a new engine is ready", F("(%.0f Hz)", rate));
        }
    }
    float peak = 0;
    for (float v : out) peak = std::max(peak, std::fabs(v));
    const double step = MaxStep(out, 2, kDelay + 2), dry = MaxStep(in, 2);
    Check(out.size() == in.size(), "no sample dropped");
    Check(peak <= 0.5f * 1.01f, "never above the dry signal", F("(peak %.4f)", peak));
    Check(step <= dry * 1.5, "no jump", F("(largest step %.5f, dry %.5f)", step, dry));
    Check(chain.Status().generation == generation + 2, "the generation counts the new engines");
    Check(!chain.Status().invalid, "nothing invalid");
}

static void Fades(const JdspApi* api)
{
    std::printf("gate and compare\n");
    Chain chain(api);
    Engine(chain, [](const JdspApi& a, ToneJdsp* e) { return a.set_reverb(e, 1, 5); });
    chain.SetGain(-6, -6);
    std::vector<float> out;
    out.reserve(48000 * 2 * 60);
    std::atomic<bool> stop{false};
    std::thread audio([&] {
        double phase = 0;
        float block[480 * 2];
        while (!stop && out.size() + 960 <= out.capacity()) {
            for (int f = 0; f < 480; f++, phase += 2 * kPi * 200 / 48000.0)
                block[2 * f] = block[2 * f + 1] = 0.4f * float(std::sin(phase));
            Run(chain, block, 480, 2, 48000);
            out.insert(out.end(), block, block + 960);
            std::this_thread::sleep_for(std::chrono::milliseconds(2));
        }
    });
    auto wait = [] { std::this_thread::sleep_for(std::chrono::milliseconds(400)); };
    wait();
    const bool acked = chain.Gate(true, 2000);
    wait();
    chain.Gate(false, 0);
    wait();
    chain.Compare(true);
    wait();
    chain.Compare(false);
    wait();
    const double half[5] = {0.5, 0, 0, 0, 0};
    chain.SetFilters(half, 1, half, 1);
    wait();
    chain.SetFilters(nullptr, 0, nullptr, 0);
    wait();
    chain.SetPower(false);
    wait();
    chain.SetPower(true);
    wait();
    stop = true;
    audio.join();
    Check(acked, "the gate is acknowledged by the audio thread");
    // a 200 Hz tone at full level of the signal moves by about 0.0105 a sample
    const double step = MaxStep(out, 2, 4800);
    Check(step < 0.02, "gate, compare, filter swap and power do not click", F("(largest step %.5f, bound 0.02)", step));
    std::printf("       blocks passed dry because the engine was busy: %u\n", chain.Status().missed_blocks);
}

static void Exploding(const JdspApi* api)
{
    std::printf("exploding script\n");
    Chain chain(api);
    const char* script = "desc: boom\n@init\na = 1;\n@sample\na *= 10;\nspl0 *= a;\nspl1 *= a;\n";
    int32_t code = 0;
    char error[256];
    Engine(chain, [&](const JdspApi& a, ToneJdsp* e) { return a.set_liveprog(e, 1, 1, script, &code, error, sizeof(error)); });
    Check(code > 0, "the script compiles", F("(code %.0f)", code));
    const std::vector<float> out = Feed(chain, Signal(48000, 2, 0.5f, 440, 48000), 2, 48000, 480);
    bool bounded = true;
    for (float v : out) bounded = bounded && std::isfinite(v) && std::fabs(v) <= 1.0f;
    const int off = Engine(chain, [](const JdspApi& a, ToneJdsp* e) { return a.take_liveprog_invalid(e, 1); });
    Check(bounded, "the output stays finite and within full scale");
    Check(off || chain.Status().invalid, "it is caught", off ? "(the engine switched the script off)" : "(the chain's guard)");
}

static void Delay(const JdspApi* api)
{
    std::printf("delay\n");
    for (int rate : {44100, 48000, 96000}) {
        Chain chain(api);
        Feed(chain, std::vector<float>(4096 * 2), 2, rate);
        Check(WaitReady(chain, rate), "engine ready");
        Everything(chain, rate, false);
        Feed(chain, std::vector<float>(size_t(rate) * 2), 2, rate, 480);
        std::vector<float> in(size_t(rate) * 2);
        in[2000] = in[2001] = 0.5f;
        const std::vector<float> out = Feed(chain, in, 2, rate, 480);
        // the direct sound: the first sample near the impulse's level (later reflections can be louder)
        size_t onset = 0;
        while (onset < out.size() / 2 && std::fabs(out[2 * onset]) < 0.01f) onset++;
        const double ms = (double(onset) - 1000) * 1000.0 / rate;
        Check(ms >= 0 && ms < 40, "impulse delay with the usual effects on is below 40 ms", F("(%.2f ms at %.0f Hz)", ms, rate));
    }
}

static void CompanderDelay(const JdspApi* api)
{
    Chain chain(api);
    const double compander[14] = {95, 200, 400, 800, 1600, 3400, 7500, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1, 0.1};
    Engine(chain, [&](const JdspApi& a, ToneJdsp* e) { return a.set_compander(e, 1, 0.22f, 2, 0, compander, 14); });
    Feed(chain, std::vector<float>(48000 * 2), 2, 48000, 480);
    std::vector<float> in(48000 * 2);
    in[2000] = in[2001] = 0.5f;
    const std::vector<float> out = Feed(chain, in, 2, 48000, 480);
    size_t peak = 0;
    for (size_t f = 0; f < out.size() / 2; f++)
        if (std::fabs(out[2 * f]) > std::fabs(out[2 * peak])) peak = f;
    const double ms = (double(peak) - 1000) / 48.0;
    const double reported = chain.Status().compander_frames / 48.0;
    std::printf("       with the compander alone the delay is %.2f ms\n", ms);
    // the measured figure leaves out the chain's own block
    Check(std::fabs(chain.Status().delay_frames / 48.0 + reported - ms) < 0.5, "the status reports the compander's delay",
          F("(%.2f ms)", reported));
}

static void Heavy(const JdspApi* api)
{
    std::printf("load and allocations\n");
    for (int rate : {48000, 96000}) {
        Chain chain(api);
        Feed(chain, std::vector<float>(4096 * 2), 2, rate);
        WaitReady(chain, rate);
        Everything(chain, rate, true);
        Feed(chain, Signal(rate, 2, 0.5f, 300, rate), 2, rate, 480);
        g_audio_allocations = 0;
        const std::vector<float> in = Signal(rate * 5, 2, 0.5f, 300, rate);
        const auto start = std::chrono::steady_clock::now();
        Feed(chain, in, 2, rate);
        const double seconds = std::chrono::duration<double>(std::chrono::steady_clock::now() - start).count();
        Check(seconds < 5, "everything heavy on runs faster than real time",
              F("(%.1f %% of real time at %.0f Hz)", seconds / 5 * 100, rate));
        // a filter swap while running
        const double half[5] = {0.5, 0, 0, 0, 0};
        chain.SetFilters(half, 1, half, 1);
        Feed(chain, in, 2, rate, 480);
        const long allocations = g_audio_allocations;
        Check(allocations == 0, "no allocation or free on the audio thread", F("(%.0f at %.0f Hz)", allocations, rate));
    }
}

// The Effects page's equalizer through the graphic EQ, and the spectrum read from the output tap.
static void EqAndSpectrum(const JdspApi* api)
{
    std::printf("equalizer and spectrum\n");
    const float hz[10] = {31.25f, 62.5f, 125, 250, 500, 1000, 2000, 4000, 8000, 16000};
    float db[10] = {};
    Check(tone::GraphicEqText(hz, db, 10).empty(), "a flat equalizer needs no graphic EQ");
    db[5] = 6;
    const std::string boost = tone::GraphicEqText(hz, db, 10);

    Chain chain(api);
    const std::vector<float> in = Signal(48000, 2, 0.1f, 1000, 48000);  // channel 2 is at 2 kHz
    Feed(chain, in, 2, 48000, 480);
    WaitReady(chain, 48000);
    Engine(chain, [&](const JdspApi& a, ToneJdsp* e) { a.set_graphic_eq(e, 1, boost.c_str()); return 0; });
    const std::vector<float> out = Feed(chain, in, 2, 48000, 480);
    double left = 0, right = 0;
    for (size_t i = 24000; i < 48000; i++) {
        left = std::max(left, std::fabs(double(out[2 * i])));
        right = std::max(right, std::fabs(double(out[2 * i + 1])));
    }
    const double at1k = 20 * std::log10(left / 0.1), at2k = 20 * std::log10(right / 0.1);
    Check(std::fabs(at1k - 6) < 1 && std::fabs(at2k) < 1, "+6 dB on the 1 kHz band", F("(1 kHz %+.2f dB, 2 kHz %+.2f dB)", at1k, at2k));

    std::vector<float> tap(tone::kSpectrumFrames * 2);
    float bands[tone::kSpectrumBandCount];
    const std::vector<float> tone1k = Signal(48000, 1, 1.0f, 1000, 48000);
    for (int f = 0; f < tone::kSpectrumFrames; f++) tap[2 * f] = tap[2 * f + 1] = tone1k[size_t(f)];
    tone::SpectrumBands(tap.data(), tone::kSpectrumFrames, 48000, bands);
    Check(bands[5] > 0.97f && bands[3] < 0.2f && bands[7] < 0.2f, "spectrum: a full-scale 1 kHz sine is in band 6",
          F("(%.2f, two octaves away %.2f %.2f)", bands[5], bands[3], bands[7]));
    Check(chain.Active() && chain.ReadTap(tap.data(), tone::kSpectrumFrames) == tone::kSpectrumFrames, "the output tap fills");

    // the equalizer is changed while audio runs, as when a slider is dragged
    std::atomic<bool> done{false};
    std::thread slider([&] {
        for (int n = 0; !done.load(); n++) {
            db[5] = float(n % 13) - 6;
            const std::string text = tone::GraphicEqText(hz, db, 10);
            Engine(chain, [&](const JdspApi& a, ToneJdsp* e) { a.set_graphic_eq(e, !text.empty(), text.c_str()); return 0; });
            std::this_thread::sleep_for(std::chrono::milliseconds(16));
        }
    });
    std::vector<float> dragged = Signal(48000 * 4, 2, 0.1f, 1000, 48000);
    for (int at = 0; at < 48000 * 4; at += 480) {
        Run(chain, dragged.data() + size_t(at) * 2, 480, 2, 48000);
        std::this_thread::sleep_for(std::chrono::milliseconds(2));
    }
    done.store(true);
    slider.join();
    double peak = 0;
    for (float v : dragged) peak = std::max(peak, std::fabs(double(v)));
    const double step = MaxStep(dragged, 2, 48000);
    Check(peak < 0.25 && step < 0.06, "equalizer changed while playing", F("(peak %.3f, largest step %.4f)", peak, step));
}

int main(int argc, char** argv)
{
    const char* library = argc > 2 ? argv[1] : "";
    g_assets = argc > 2 ? argv[2] : argc > 1 ? argv[1] : "";
    const JdspApi* api = Load(library);
    if (!api) {
        std::printf("jamesdsp could not be loaded\n");
        return 2;
    }
#ifdef __GLIBC__
    std::printf("allocation counter: malloc and friends of the program and the library\n");
#else
    std::printf("allocation counter: operator new of the chain only (not the library's malloc)\n");
#endif
    Transparency(api);
    RateSwitch(api);
    Fades(api);
    Exploding(api);
    Delay(api);
    CompanderDelay(api);
    EqAndSpectrum(api);
    Heavy(api);
    std::puts(g_failures ? "FAIL" : "PASS");
    return g_failures != 0;
}
